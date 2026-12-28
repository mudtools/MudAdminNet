using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 全文定位工具（grep_chunks）：绑定库解析、模式校验、同参去重、线性安全正则调用与命中入账。
/// </summary>
internal sealed class GrepChunksRetrievalTool(
    IEnumerable<IAiKnowledgeGrepReader> grepReaders,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options) : IAiRetrievalTool
{
    private readonly IAiKnowledgeGrepReader? _grepReader = grepReaders.FirstOrDefault();

    public string ToolName => AiToolCatalog.GrepChunksToolName;

    public AIFunction CreateFunction(AiRetrievalToolContext context, string description)
        => RetrievalToolSupport.CreateFromCarrier(new Carrier(this, context), nameof(Carrier.Invoke), ToolName,
            description);

    public AIFunction CreatePlaceholder(string description)
        => RetrievalToolSupport.Placeholder(ToolName, description);

    /// <summary>执行一次全文定位：编译失败按错误码回落 blocked 信封，成功则下发带稳定编号的命中。</summary>
    public async Task<string> GrepChunksAsync(AiGrepChunksCall call, CancellationToken ct)
    {
        var scope = call.Scope;
        var toolName = AiToolCatalog.GrepChunksToolName;
        if (_grepReader is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "error");
            return Error("error", "知识全文定位服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(call.KnowledgeId,
            call.KnowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "forbidden");
            return reject!;
        }

        var normalizedPattern = call.Pattern?.Trim();
        if (string.IsNullOrEmpty(normalizedPattern))
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "blocked");
            return BlockedEnvelope("invalid_argument", "pattern 不能为空");
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(call.Intent,
            options.CurrentValue.Rag.Judge.IntentRequired, normalizedPattern);
        if (intentError is not null)
        {
            return intentError;
        }

        var effectiveIsRegex = call.IsRegex ?? false;
        var effectiveLimit = Math.Clamp(call.Limit ?? RetrievalToolSupport.MaxGrepLimit, 1,
            RetrievalToolSupport.MaxGrepLimit);
        var callKey = $"grep_chunks|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedPattern}|"
            + $"{effectiveIsRegex}|{effectiveLimit}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, call.Budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一全文定位参数每轮调用已达上限。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, call.Budget) is { } budgetReject)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "blocked");
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var result = await _grepReader.GrepAsync(new AiKnowledgeGrepQuery(scope.UserId, effectiveKnowledgeId.Value,
            normalizedPattern, effectiveIsRegex, effectiveLimit), ct);
        if (!result.Compiled)
        {
            return await DescribeBlockedAsync(result, ct).ConfigureAwait(false);
        }

        var hits = await ProjectHitsAsync(scope, result, ct).ConfigureAwait(false);
        AiKnowledgeMetrics.OnNavigateCall(toolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = RetrievalToolSupport.IdString(effectiveKnowledgeId.Value),
            pattern = normalizedPattern,
            isRegex = effectiveIsRegex,
            hits,
            scannedChunks = result.ScannedChunks,
            message = result.Message,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    /// <summary>把编译/护栏拦截映射为中文提示信封，未知错误码保留端口原文（脱敏后）。</summary>
    private async Task<string> DescribeBlockedAsync(AiKnowledgeGrepResult result, CancellationToken ct)
    {
        AiKnowledgeMetrics.OnNavigateCall(ToolName, result.Status);
        var message = result.ErrorCode switch
        {
            AiKnowledgeGrepErrorCodes.RegexUnsupported =>
                "正则语法不受支持（不支持环视、反向引用或原子组），请改用子串、简单 | 分支、字符类或简单量词重写",
            AiKnowledgeGrepErrorCodes.RegexBlocked =>
                "正则匹配超时或触发安全拦截，请缩小模式匹配范围或减少特殊量词后重试",
            _ => await MaskAsync(result.Message, ct)
        };
        return Serialize(new
        {
            status = "blocked",
            code = result.ErrorCode ?? result.Status,
            errorCode = result.ErrorCode,
            message,
            scannedChunks = result.ScannedChunks,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    /// <summary>把定位命中入账并投影为带位置区间的片段。</summary>
    private async Task<List<object>> ProjectHitsAsync(AiTurnToolScope scope, AiKnowledgeGrepResult result,
        CancellationToken ct)
    {
        var hits = new List<object>(result.Hits.Count);
        foreach (var hit in result.Hits)
        {
            var entry = scope.Retrieval.RegisterRead(hit.ChunkId, hit.DocumentId, hit.KnowledgeId,
                string.Empty, hit.ChunkNo, await MaskAsync(hit.FileName, ct), hit.DocumentCode,
                await MaskAsync(hit.Heading, ct), await MaskAsync(hit.Snippet, ct)).Entry;
            hits.Add(new
            {
                n = entry.IdNumber,
                chunkId = RetrievalToolSupport.IdString(hit.ChunkId),
                documentId = RetrievalToolSupport.IdString(hit.DocumentId),
                chunkNo = hit.ChunkNo,
                fileName = entry.FileName,
                heading = entry.Heading,
                startPosition = hit.StartPosition,
                endPosition = hit.EndPosition,
                snippet = entry.Snippet
            });
        }

        return hits;
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private sealed class Carrier(GrepChunksRetrievalTool owner, AiRetrievalToolContext context)
    {
        public async Task<string> Invoke(string? knowledgeId = null, string? pattern = null, bool? isRegex = null,
            int? limit = null, string? intent = null, CancellationToken ct = default)
        {
            var call = new AiGrepChunksCall(context.Scope, context.AgentId, context.AgentVersionId,
                context.KnowledgeIds, context.Config, context.Budget, knowledgeId, pattern, isRegex, limit, intent);
            return await owner.GrepChunksAsync(call, ct).ConfigureAwait(false);
        }
    }
}
