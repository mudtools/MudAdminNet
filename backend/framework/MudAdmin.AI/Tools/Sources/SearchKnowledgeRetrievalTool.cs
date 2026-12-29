using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 语义检索工具（search_knowledge）：入参校验、同参去重、预算判定、命中入账与 Claim 区块组装。
/// </summary>
internal sealed partial class SearchKnowledgeRetrievalTool(
    IEnumerable<IKnowledgeRetriever> knowledgeRetrievers,
    IEnumerable<IAiKnowledgeClaimReader> claimReaders,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options,
    ILogger<SearchKnowledgeRetrievalTool> logger) : IAiRetrievalTool
{
    /// <summary>检索请求默认上下文上限（与契约默认值一致）。</summary>
    private const int DefaultMaxContextChars = 24_000;

    private const int MaxToolClaims = 60;

    private readonly IKnowledgeRetriever? _retriever = knowledgeRetrievers.FirstOrDefault();
    private readonly IAiKnowledgeClaimReader? _claimReader = claimReaders.FirstOrDefault();

    public string ToolName => AiToolCatalog.SearchKnowledgeToolName;

    public AIFunction CreateFunction(AiRetrievalToolContext context, string description)
        => RetrievalToolSupport.CreateFromCarrier(new Carrier(this, context), nameof(Carrier.Invoke), ToolName,
            description);

    public AIFunction CreatePlaceholder(string description)
        => RetrievalToolSupport.Placeholder(ToolName, description);

    /// <summary>执行一次语义检索并产出命中片段与 Claim 区块（命中统一入账本并脱敏）。</summary>
    public async Task<string> SearchAsync(AiSearchKnowledgeCall call, CancellationToken ct)
    {
        var scope = call.Scope;
        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(call.Intent,
            options.CurrentValue.Rag.Judge.IntentRequired, call.Question);
        if (intentError is not null)
        {
            return intentError;
        }

        if (string.IsNullOrWhiteSpace(call.Question))
        {
            return Error("error", "检索问题不能为空");
        }

        var normalized = call.Question.Trim();
        var sameCallKey = $"search_knowledge|{intentValue}|{normalized}|{call.TopK}";
        if (!scope.Retrieval.TryBeginSameCall(sameCallKey, call.Budget.MaxSameCall))
        {
            return BlockedEnvelope("retrieval_repeat_blocked",
                "相同问题与 intent 的检索调用已达上限；请基于已有命中继续推理或收口，不要重复检索。");
        }

        if (call.Budget.IsExhausted(scope.Retrieval.SearchCallCount, scope.Retrieval.TotalChars)
            || scope.Retrieval.IsWallClockExceeded(call.Budget.MaxWallClock))
        {
            return BlockedEnvelope("retrieval_budget_exhausted",
                "本轮检索预算已用完；请基于已检索到的内容回答，或说明资料不足以得出结论。");
        }

        if (_retriever is null)
        {
            return Error("error", "知识检索服务当前不可用，请稍后重试");
        }

        scope.Retrieval.MarkSearchStarted();
        var effectiveConfig = call.TopK is > 0
            ? call.Config with { TopK = Math.Clamp(call.TopK.Value, 1, 50) }
            : call.Config;
        try
        {
            var result = await _retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                scope.UserId, call.AgentId, call.AgentVersionId, normalized, call.KnowledgeIds, effectiveConfig,
                DefaultMaxContextChars, JudgeIntent: intentValue), ct);

            AiKnowledgeMetrics.AgenticRoundCount.Add(1,
                new KeyValuePair<string, object?>("agentId", call.AgentId),
                new KeyValuePair<string, object?>("depth", call.Budget.Depth));

            var projection = await ProjectHitsAsync(scope, call, result, ct).ConfigureAwait(false);
            scope.Retrieval.CompleteSearchCall(projection.NewContentCount > 0);
            var claims = await BuildClaimsBlockAsync(scope.UserId, call.KnowledgeIds, projection.EntryByChunk, ct)
                .ConfigureAwait(false);
            EmitClaimMetrics(claims.Count, projection.SeenCount);

            var status = projection.Hits.Count == 0 ? "no_hit" : "ok";
            var hint = RetrievalToolSupport.AppendWatchdog(RetrievalToolSupport.HintPrefix, scope.Retrieval,
                projection.Hits.Count > 0);
            return Serialize(new
            {
                status,
                claims,
                hits = projection.Hits,
                servedUnread = scope.Retrieval.UnreadFileNames(),
                hint
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogRetrievalSearchFailed(logger, ex, call.AgentId, call.AgentVersionId);
            return Error("error", "知识检索失败，请稍后重试或换一种问法");
        }
    }

    /// <summary>把检索命中投影为下发片段：新内容给正文，重复内容只给指针与稳定编号。</summary>
    private async Task<(List<object> Hits, int NewContentCount, int SeenCount, Dictionary<long, int> EntryByChunk)>
        ProjectHitsAsync(AiTurnToolScope scope, AiSearchKnowledgeCall call, AiKnowledgeRetrievalResult result,
        CancellationToken ct)
    {
        var blocks = result.ContextBlocks;
        var hits = new List<object>(result.Citations.Count);
        var entryByChunk = new Dictionary<long, int>();
        var newContentCount = 0;
        var seenCount = 0;
        for (var index = 0; index < result.Citations.Count; index++)
        {
            var citation = result.Citations[index];
            var fileName = await MaskAsync(citation.FileName, ct);
            var snippet = await MaskAsync(citation.Snippet, ct);
            var heading = await MaskAsync(citation.Heading, ct);
            var body = blocks is not null && blocks.Count > index
                && !string.IsNullOrEmpty(blocks[index].Body)
                    ? await MaskAsync(blocks[index].Body, ct)
                    : snippet;
            var registered = scope.Retrieval.Register(citation with { FileName = fileName }, snippet, body);
            var entry = registered.Entry;
            entryByChunk[citation.ChunkId] = entry.IdNumber;
            if (registered.IsNewContent)
            {
                newContentCount++;
                hits.Add(new
                {
                    n = entry.IdNumber,
                    seen = false,
                    chunkId = RetrievalToolSupport.IdString(citation.ChunkId),
                    documentCode = citation.DocumentCode,
                    fileName,
                    chunkNo = citation.ChunkNo,
                    score = Math.Round(citation.Score, 4),
                    snippet = entry.Snippet,
                    heading,
                    @ref = $"[ID:{entry.IdNumber}]"
                });
            }
            else
            {
                seenCount++;
                hits.Add(new
                {
                    n = entry.IdNumber,
                    seen = true,
                    chunkId = RetrievalToolSupport.IdString(citation.ChunkId),
                    documentCode = citation.DocumentCode,
                    fileName,
                    chunkNo = citation.ChunkNo,
                    score = Math.Round(citation.Score, 4),
                    snippet = (string?)null,
                    heading,
                    @ref = $"[ID:{entry.IdNumber}]",
                    pointer = $"正文已在本次会话前序工具结果中下发，请直接引用 [ID:{entry.IdNumber}]"
                });
            }
        }

        return (hits, newContentCount, seenCount, entryByChunk);
    }

    /// <summary>为本次命中的分段附加 Claim 区块；失败降级为空区块，不阻断命中下发。</summary>
    private async Task<List<object>> BuildClaimsBlockAsync(long userId, IReadOnlyList<long> knowledgeIds,
        Dictionary<long, int> entryByChunk, CancellationToken ct)
    {
        var result = new List<object>();
        if (_claimReader is null || entryByChunk.Count == 0)
        {
            return result;
        }

        try
        {
            var chunkIds = entryByChunk.Keys.Take(100).ToArray();
            var items = await _claimReader.ListByChunksAsync(new KnowledgeClaimQuery(userId, knowledgeIds, null,
                chunkIds, MaxToolClaims), ct);
            foreach (var item in items.OrderBy(item => entryByChunk.GetValueOrDefault(item.ChunkId)).Take(40))
            {
                if (!entryByChunk.TryGetValue(item.ChunkId, out var n))
                {
                    continue;
                }

                var statement = await MaskAsync(item.Statement, ct);
                var quote = string.Equals(item.QuoteStatus, AiKnowledgeClaimQuoteStatus.Exact, StringComparison.Ordinal)
                    ? await MaskAsync(item.Quote, ct)
                    : null;
                result.Add(RetrievalToolSupport.ClaimView(statement, quote, item.QuoteStatus, n, item.ChunkId));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogClaimBlockFailed(logger, ex);
            return [];
        }

        return result;
    }

    private static void EmitClaimMetrics(int claimsCount, int seenCount)
    {
        if (claimsCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.SearchKnowledgeToolName, "claimed");
        }

        if (seenCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.SearchKnowledgeToolName, "seen");
        }
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private sealed class Carrier(SearchKnowledgeRetrievalTool owner, AiRetrievalToolContext context)
    {
        public async Task<string> Invoke(string? question = null, int? topK = null, string? intent = null,
            CancellationToken ct = default)
        {
            var call = new AiSearchKnowledgeCall(context.Scope, context.AgentId, context.AgentVersionId,
                context.KnowledgeIds, context.Config, context.Budget, question, topK, intent);
            return await owner.SearchAsync(call, ct).ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Agentic 知识检索失败，已回错误信封（agentId={AgentId}, versionId={AgentVersionId}）")]
        public static partial void LogRetrievalSearchFailed(ILogger logger, Exception exception,
            long agentId, long agentVersionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索结果附加 Claim 区块失败，仅返回命中片段")]
        public static partial void LogClaimBlockFailed(ILogger logger, Exception exception);
    }
}
