using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Serialization;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 候选相关性判官：按本次检索意图与侧别对召回候选逐批打分（0~1），低于阈值者过滤。
/// <para>
/// <b>失败语义</b>：单批调用或解析失败只保留该批候选并计入 <see cref="AiDecisionJudgeOutcome.DegradedBatches"/>；
/// 仅全部批次失败才整体降级并累计该模型键熔断失败；至少一批成功即恢复正常并清零连续失败计数。
/// 头部 <c>KeepTopN</c> 候选直接豁免保留且不占用批次索引。
/// </para>
/// <para>
/// <b>用量归因</b>：判定按 <see cref="AiUsageScenes.Retrieval"/> 落一行用量并累计真实 token，写失败只告警，不占对话配额。
/// </para>
/// </summary>
public sealed partial class DecisionJudge(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    AiJudgeCircuitBreakerRegistry breakerRegistry,
    IAiUsageRecorder? usageRecorder = null) : IDecisionJudge
{
    /// <summary>单条候选进入打分 prompt 的最大字符数，超出截断（控制 prompt 体积）。</summary>
    internal const int MaxSnippetChars = 1_500;

    private readonly ILogger _logger = loggerFactory.CreateLogger<DecisionJudge>();

    public async Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
        CancellationToken ct = default)
    {
        var allChunkIds = request.Candidates.Select(static candidate => candidate.ChunkId).ToArray();
        var judge = ragOptions.Value.Judge;
        if (request.Candidates.Count == 0)
        {
            return new AiDecisionJudgeOutcome(false, "empty", allChunkIds, []);
        }

        if (!judge.Enabled)
        {
            return new AiDecisionJudgeOutcome(false, "disabled", allChunkIds, []);
        }

        var model = await ResolveModelAsync(judge.ModelKey, ct).ConfigureAwait(false);
        if (model is null)
        {
            AiKnowledgeMetrics.OnJudge(1, "degraded", "model_missing");
            Log.ModelMissing(_logger);
            return new AiDecisionJudgeOutcome(true, "model_missing", allChunkIds, []);
        }

        if (breakerRegistry.IsOpen(model.ModelKey, judge.BreakerRecoverySeconds))
        {
            AiKnowledgeMetrics.OnJudge(1, "degraded", "circuit_open");
            Log.LogBreakerOpen(_logger);
            return new AiDecisionJudgeOutcome(true, "circuit_open", allChunkIds, []);
        }

        var keepTopN = Math.Clamp(request.KeepTopN, 0, 50);
        var exemptCount = Math.Min(keepTopN, request.Candidates.Count);
        var toScore = request.Candidates.Skip(exemptCount).ToArray();
        if (toScore.Length == 0)
        {
            return new AiDecisionJudgeOutcome(false, null, allChunkIds, [], 0);
        }

        var startedAt = Stopwatch.GetTimestamp();
        var batchResult = await ScoreBatchesAsync(model, request, toScore, judge, ct).ConfigureAwait(false);
        var anySucceeded = batchResult.FailedBatches < batchResult.TotalBatches;
        await RecordAsync(request.UserId, model, startedAt, batchResult.InputTokens, batchResult.OutputTokens,
            anySucceeded).ConfigureAwait(false);

        if (batchResult.FailedBatches > 0)
        {
            AiKnowledgeMetrics.OnJudgeBatchDegraded(request.Side, batchResult.FailedBatches);
        }

        if (!anySucceeded)
        {
            breakerRegistry.RecordFailure(model.ModelKey, judge.BreakerFailureThreshold);
            var reason = batchResult.FailureReason ?? "error";
            AiKnowledgeMetrics.OnJudge(1, "degraded", reason);
            Log.LogJudgeAllBatchesFailed(_logger, model.ModelKey, batchResult.TotalBatches, reason);
            return new AiDecisionJudgeOutcome(true, reason, allChunkIds, [], batchResult.FailedBatches);
        }

        breakerRegistry.RecordSuccess(model.ModelKey);
        var threshold = Math.Clamp(judge.Threshold, 0d, 1d);
        var keptSet = new HashSet<long>();
        for (var i = 0; i < exemptCount; i++)
        {
            keptSet.Add(request.Candidates[i].ChunkId);
        }

        var scores = new List<AiDecisionJudgeScore>(toScore.Length);
        for (var i = 0; i < toScore.Length; i++)
        {
            if (batchResult.Scores[i] is { } score)
            {
                scores.Add(new AiDecisionJudgeScore(toScore[i].ChunkId, score));
                if (score >= threshold)
                {
                    keptSet.Add(toScore[i].ChunkId);
                }
            }
            else
            {
                keptSet.Add(toScore[i].ChunkId);
            }
        }

        var kept = request.Candidates
            .Where(candidate => keptSet.Contains(candidate.ChunkId))
            .Select(static candidate => candidate.ChunkId)
            .ToArray();
        AiKnowledgeMetrics.OnJudge(kept.Length, "kept");
        AiKnowledgeMetrics.OnJudge(allChunkIds.Length - kept.Length, "dropped");
        if (kept.Length != allChunkIds.Length)
        {
            Log.LogCandidatesFiltered(_logger, allChunkIds.Length - kept.Length, allChunkIds.Length, threshold);
        }

        return new AiDecisionJudgeOutcome(false, null, kept, scores, batchResult.FailedBatches);
    }

    /// <summary>按批独立打分：单批失败只降级本批；每批独立超时令牌，互不拖累成功批次。</summary>
    private async Task<BatchAggregate> ScoreBatchesAsync(AiModelDescriptor model, AiDecisionJudgeRequest request,
        AiDecisionJudgeCandidate[] candidates, AiRagJudgeOptions judge, CancellationToken ct)
    {
        var batchSize = Math.Clamp(judge.MaxCandidatesPerCall, 1, candidates.Length);
        var batchCount = (candidates.Length + batchSize - 1) / batchSize;
        var perBatch = new BatchScore[batchCount];

        if (batchCount == 1)
        {
            perBatch[0] = await ScoreOneBatchSafelyAsync(model, request,
                candidates.Skip(0).Take(batchSize).ToArray(), judge, ct).ConfigureAwait(false);
        }
        else
        {
            var concurrency = Math.Clamp(judge.MaxConcurrent, 1, batchCount);
            using var gate = new SemaphoreSlim(concurrency, concurrency);
            var tasks = Enumerable.Range(0, batchCount).Select(async batchIndex =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var slice = candidates.Skip(batchIndex * batchSize).Take(batchSize).ToArray();
                    perBatch[batchIndex] = await ScoreOneBatchSafelyAsync(model, request, slice, judge, ct)
                        .ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        var scores = new double?[candidates.Length];
        var failedBatches = 0;
        var inputTokens = 0;
        var outputTokens = 0;
        string? lastReason = null;
        for (var b = 0; b < batchCount; b++)
        {
            var item = perBatch[b];
            inputTokens += item.InputTokens;
            outputTokens += item.OutputTokens;
            if (item.Scores is null)
            {
                failedBatches++;
                lastReason = item.FailureReason ?? lastReason;
                continue;
            }

            for (var i = 0; i < item.Scores.Length; i++)
            {
                scores[b * batchSize + i] = item.Scores[i];
            }
        }

        return new BatchAggregate(scores, failedBatches, batchCount, lastReason, inputTokens, outputTokens);
    }

    private async Task<BatchScore> ScoreOneBatchSafelyAsync(AiModelDescriptor model,
        AiDecisionJudgeRequest request, AiDecisionJudgeCandidate[] slice,
        AiRagJudgeOptions judge, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(judge.TimeoutSeconds, 1, 60)));
        try
        {
            var invocation = await ScoreBatchAsync(model, request, slice, timeout.Token).ConfigureAwait(false);
            var scores = AiClaimFilter.ParseProbabilities(invocation.Text, slice.Length);
            return scores is null
                ? new BatchScore(null, "parse_failed", invocation.InputTokens, invocation.OutputTokens)
                : new BatchScore(scores, null, invocation.InputTokens, invocation.OutputTokens);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            Log.LogJudgeFailed(_logger, ex, model.ModelKey, "timeout");
            return new BatchScore(null, "timeout", 0, 0);
        }
        catch (Exception ex)
        {
            Log.LogJudgeFailed(_logger, ex, model.ModelKey, "error");
            return new BatchScore(null, "error", 0, 0);
        }
    }

    private async Task<AiStructuredInvocation> ScoreBatchAsync(AiModelDescriptor model,
        AiDecisionJudgeRequest request, AiDecisionJudgeCandidate[] candidates, CancellationToken ct)
    {
        var client = clientProvider.GetClient(model);
        var budget = Math.Clamp(candidates.Length * 24, 128, 2_000);
        // 推理型模型会把预算耗在思考上导致正文为空，由统一口径关闭推理并抬升预算重试一次。
        return await AiStructuredInvoker.InvokeAsync(client,
            new ChatMessage(ChatRole.User, BuildPrompt(request, candidates)), budget,
            text => AiClaimFilter.ParseProbabilities(text, candidates.Length) is not null, ct: ct)
            .ConfigureAwait(false);
    }

    /// <summary>判官提示词：按本次检索意图与侧别判定候选是否足以服务目的；index 为本批局部 0 基编号。</summary>
    private static string BuildPrompt(AiDecisionJudgeRequest request,
        AiDecisionJudgeCandidate[] candidates)
    {
        var intent = string.IsNullOrWhiteSpace(request.Intent) ? request.Question : request.Intent.Trim();
        var toolLabel = string.IsNullOrWhiteSpace(request.ToolName) ? "未指定" : request.ToolName;
        var prompt = new System.Text.StringBuilder();
        prompt.AppendLine("你是检索候选相关性判官。请判断每个候选片段是否足以服务「本次检索目的」，而不只判断它与原始问题的大致相关性。");
        prompt.AppendLine("判定侧别取值说明：Snippet=片段摘要能否支撑回答；DeepRead=是否值得精读全文；Claim=能否支撑事实主张核验。");
        prompt.AppendLine("只输出 JSON，格式为 {\"items\":[{\"index\":0,\"prob\":0.91}]}：index 为候选编号（从 0 开始），prob 为 0 到 1 的适配概率；必须覆盖全部候选，不要输出任何解释。");
        prompt.AppendLine();
        prompt.AppendLine("检索意图（判定基准）：").AppendLine(intent);
        prompt.AppendLine("判定侧别（Side）：").AppendLine(request.Side);
        prompt.AppendLine("来源工具：").AppendLine(toolLabel);
        prompt.AppendLine("用户原始问题（背景参考）：").AppendLine(request.Question);
        prompt.AppendLine();
        prompt.AppendLine("候选片段：");
        for (var i = 0; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            prompt.Append("【候选 ").Append(i).Append("】文件：").Append(candidate.FileName);
            if (!string.IsNullOrWhiteSpace(candidate.Heading))
            {
                prompt.Append("；标题：").Append(candidate.Heading);
            }

            prompt.AppendLine();
            var snippet = candidate.Snippet;
            prompt.AppendLine(snippet.Length <= MaxSnippetChars ? snippet : snippet[..MaxSnippetChars]);
        }

        return prompt.ToString();
    }

    /// <summary>配置模型键优先，否则取默认聊天模型；无可用模型返回 null（由调用方降级）。</summary>
    private async Task<AiModelDescriptor?> ResolveModelAsync(string? modelKey, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(modelKey))
        {
            return await modelRegistry.FindAsync(modelKey, ct).ConfigureAwait(false);
        }

        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        return chatModels.FirstOrDefault(candidate => candidate.IsDefault) ?? chatModels.FirstOrDefault();
    }

    /// <summary>按 Retrieval 场景记一行；写失败只告警，不影响检索主流程。</summary>
    private async Task RecordAsync(long userId, AiModelDescriptor model, long startedAt,
        int inputTokens, int outputTokens, bool success)
    {
        if (usageRecorder is null)
        {
            return;
        }

        try
        {
            await usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Retrieval,
                startedAt, inputTokens, outputTokens, success, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.LogUsageRecordFailed(_logger, ex, model.ModelKey);
        }
    }

    private sealed record BatchScore(double[]? Scores, string? FailureReason, int InputTokens, int OutputTokens);

    private sealed record BatchAggregate(double?[] Scores, int FailedBatches, int TotalBatches,
        string? FailureReason, int InputTokens, int OutputTokens);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "候选判官完成：过滤 {Dropped}/{Total} 条（阈值 {Threshold:F2}）")]
        public static partial void LogCandidatesFiltered(ILogger logger, int dropped, int total, double threshold);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "候选判官全部 {BatchCount} 批失败（模型 {ModelKey}，原因 {Reason}），整体降级全部保留")]
        public static partial void LogJudgeAllBatchesFailed(ILogger logger, string modelKey, int batchCount,
            string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官失败（模型 {ModelKey}，原因 {Reason}），本批降级全部保留")]
        public static partial void LogJudgeFailed(ILogger logger, Exception exception, string modelKey, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官写入用量失败（模型 {ModelKey}），忽略")]
        public static partial void LogUsageRecordFailed(ILogger logger, Exception exception, string modelKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "没有可用的聊天模型，候选判官已跳过并全部保留")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "候选判官熔断开启，恢复期内直接全部保留")]
        public static partial void LogBreakerOpen(ILogger logger);
    }
}
