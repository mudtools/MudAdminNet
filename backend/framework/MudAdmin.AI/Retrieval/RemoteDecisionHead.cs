using System.Net.Http;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 外置判定头：把「意图 + 候选摘要」POST 到部署配置的判定服务，按返回的 ChunkId 决定保留项。
/// <para>
/// <b>合规</b>：出站必经 <see cref="OutboundPolicyGuard"/>（策略 + 公网校验）；
/// 请求不含 UserId/Question/Score/KnowledgeId 与租户密钥，只带已脱敏且限长的片段摘要；
/// <c>ApiKeySecretRef</c> 为部署注入的密钥引用（禁止明文入库）。
/// </para>
/// <para>
/// <b>失败语义</b>：端点缺失、出站被拦、超时、HTTP 非成功、响应解析失败或未知候选，
/// 一律整批降级「全部保留」，单独计入 <see cref="AiRagMetrics.JudgeRemoteFailureCount"/>。
/// </para>
/// </summary>
internal sealed partial class RemoteDecisionHead(
    IOutboundHttpClient outboundHttp,
    IOptionsMonitor<AiRagJudgeHeadOptions> options,
    IOptionsMonitor<OutboundPolicyOptions> outbound,
    ILogger<RemoteDecisionHead> logger) : IDecisionHead
{
    /// <summary>单条候选进入远程请求的最大字符数，超出截断（与本地判官预算一致）。</summary>
    internal const int MaxSnippetChars = 1_500;

    /// <summary>检索意图进入远程请求的最大字符数，超出截断。</summary>
    internal const int MaxIntentChars = 4_000;

    /// <summary>
    /// 远程 prob 的本地保留线：达到该概率才算相关；未回传的候选按「缺失即保留」处理，
    /// 避免服务端漏项把候选误删（与解析失败整批保留的保守口径一致）。
    /// </summary>
    internal const double KeepProbability = 0.5;

    private readonly ILogger _logger = logger;

    public async Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
        CancellationToken ct = default)
    {
        var allChunkIds = request.Candidates.Select(static candidate => candidate.ChunkId).ToArray();
        if (request.Candidates.Count == 0)
        {
            return new AiDecisionJudgeOutcome(false, "empty", allChunkIds, []);
        }

        var settings = options.CurrentValue;
        if (!TryResolveEndpoint(settings.Endpoint, out var endpoint))
        {
            return Degraded(allChunkIds, "endpoint_missing");
        }

        try
        {
            await OutboundPolicyGuard.EnsureAllowedAsync(endpoint, outbound.CurrentValue.AiDecisionHead,
                "外置判定头", ct).ConfigureAwait(false);
        }
        catch (DomainException ex)
        {
            Log.LogRemoteBlocked(_logger, ex.Message);
            return Degraded(allChunkIds, "policy_blocked");
        }

        // KeepTopN 豁免与本地同口径：头部候选不参与远程打分、直接保留且不占用请求体积。
        var keepTopN = Math.Clamp(request.KeepTopN, 0, 50);
        var exemptCount = Math.Min(keepTopN, request.Candidates.Count);
        var exemptIds = request.Candidates.Take(exemptCount).Select(static candidate => candidate.ChunkId)
            .ToHashSet();
        var toScore = request.Candidates.Skip(exemptCount).ToArray();
        if (toScore.Length == 0)
        {
            return new AiDecisionJudgeOutcome(false, null, allChunkIds, []);
        }

        var payload = new AiRemoteDecisionHeadRequest(
            Intent: Truncate(string.IsNullOrWhiteSpace(request.Intent) ? request.Question : request.Intent,
                MaxIntentChars),
            Candidates: toScore.Select(candidate => new AiRemoteDecisionHeadCandidate(
                    candidate.ChunkId,
                    candidate.FileName,
                    candidate.Heading,
                    Truncate(candidate.Snippet, MaxSnippetChars)))
                .ToArray(),
            Side: request.Side,
            ToolName: request.ToolName);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(settings.TimeoutMs, 500, 60_000)));

            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload, JsonDefaults.Web),
                    Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(settings.ApiKeySecretRef))
            {
                // 密钥由部署注入到配置（引用值即最终下发值），绝不写入日志或候选摘要。
                message.Headers.Add("X-Api-Key", settings.ApiKeySecretRef);
            }

            using var response = await outboundHttp.CreateClient(OutboundClientKeys.AiDecisionHead)
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Degraded(allChunkIds, $"http_{(int)response.StatusCode}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            var judged = await JsonSerializer.DeserializeAsync<AiRemoteDecisionHeadResponse>(
                stream, JsonDefaults.Web, timeout.Token).ConfigureAwait(false);
            if (judged?.Items is not { } items)
            {
                return Degraded(allChunkIds, "parse_failed");
            }

            // 未知 ChunkId 直接忽略（防止服务端串号泄漏其它候选）；未回传项按保留处理。
            var scored = new Dictionary<long, double>();
            foreach (var item in items)
            {
                if (!exemptIds.Contains(item.ChunkId)
                    && toScore.Any(candidate => candidate.ChunkId == item.ChunkId)
                    && double.IsFinite(item.Prob))
                {
                    scored[item.ChunkId] = Math.Clamp(item.Prob, 0d, 1d);
                }
            }

            // 缺失即保留：服务端未回传的候选视同未判（与本地判官缺省分数保留语义一致），
            // 只按显式回传且达到保留线的概率剔除；未知 ChunkId 已在上面忽略。
            var kept = request.Candidates
                .Where(candidate => exemptIds.Contains(candidate.ChunkId)
                                    || !scored.ContainsKey(candidate.ChunkId)
                                    || scored[candidate.ChunkId] >= KeepProbability)
                .Select(static candidate => candidate.ChunkId)
                .ToArray();
            var scores = scored.Select(pair => new AiDecisionJudgeScore(pair.Key, pair.Value)).ToArray();
            AiKnowledgeMetrics.OnJudge(kept.Length, "kept", head: AiDecisionHeadModes.Remote);
            AiKnowledgeMetrics.OnJudge(allChunkIds.Length - kept.Length, "dropped",
                head: AiDecisionHeadModes.Remote);
            return new AiDecisionJudgeOutcome(false, null, kept, scores);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            Log.LogRemoteFailed(_logger, ex, "timeout");
            return Degraded(allChunkIds, "timeout");
        }
        catch (JsonException ex)
        {
            Log.LogRemoteFailed(_logger, ex, "parse_failed");
            return Degraded(allChunkIds, "parse_failed");
        }
        catch (Exception ex)
        {
            Log.LogRemoteFailed(_logger, ex, "error");
            return Degraded(allChunkIds, "error");
        }
    }

    private static AiDecisionJudgeOutcome Degraded(long[] allChunkIds, string reason)
    {
        AiRagMetrics.OnJudgeRemoteFailure(reason);
        AiKnowledgeMetrics.OnJudge(1, "degraded", reason, AiDecisionHeadModes.Remote);
        return new AiDecisionJudgeOutcome(true, reason, allChunkIds, [], 1);
    }

    private static bool TryResolveEndpoint(string? endpoint, out Uri value)
    {
        if (string.IsNullOrWhiteSpace(endpoint)
            || !Uri.TryCreate(endpoint, UriKind.Absolute, out var parsed))
        {
            value = null!;
            return false;
        }

        value = parsed;
        return value.Scheme is "http" or "https";
    }

    private static string Truncate(string value, int maxChars)
        => value.Length <= maxChars ? value : value[..maxChars];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "外置判定头被出站策略拦截：{Reason}")]
        public static partial void LogRemoteBlocked(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "外置判定头调用失败（原因 {Reason}），本批降级全部保留")]
        public static partial void LogRemoteFailed(ILogger logger, Exception exception, string reason);
    }
}
