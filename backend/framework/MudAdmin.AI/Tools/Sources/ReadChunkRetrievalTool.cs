using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 分段窗口精读工具（read_chunk）：入参校验、同参去重、预算判定、锚点窗口读取、Claim 优先投影与邻域摘要。
/// </summary>
internal sealed partial class ReadChunkRetrievalTool(
    IEnumerable<IAiKnowledgeDocumentReader> documentReaders,
    IEnumerable<IAiKnowledgeClaimReader> claimReaders,
    IAiContentMasker contentMasker,
    ILogger<ReadChunkRetrievalTool> logger) : IAiRetrievalTool
{
    private const int NeighborContentChars = 300;

    private const int MaxToolClaims = 60;

    private readonly IAiKnowledgeDocumentReader? _documentReader = documentReaders.FirstOrDefault();
    private readonly IAiKnowledgeClaimReader? _claimReader = claimReaders.FirstOrDefault();

    public string ToolName => AiToolCatalog.ReadChunkToolName;

    public AIFunction CreateFunction(AiRetrievalToolContext context, string description)
        => RetrievalToolSupport.CreateFromCarrier(new Carrier(this, context), nameof(Carrier.Invoke), ToolName,
            description);

    public AIFunction CreatePlaceholder(string description)
        => RetrievalToolSupport.Placeholder(ToolName, description);

    /// <summary>执行一次分段窗口精读并产出锚点片段、邻域摘要与扁平 Claim 列表。</summary>
    public async Task<string> ReadChunkAsync(AiReadChunkCall call, CancellationToken ct)
    {
        var scope = call.Scope;
        if (!TryValidate(call, out var docId, out var anchorIds, out var error))
        {
            return error!;
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(call.Intent, required: false, fallback: null);
        if (intentError is not null)
        {
            return intentError;
        }

        var neighborsCount = Math.Clamp(call.NumberNeighbors ?? 0, 0, RetrievalToolSupport.MaxNeighborCount);
        var sameCallKey = $"read_chunk|{intentValue}|{docId}|{string.Join(",", anchorIds)}|{neighborsCount}"
            + $"{call.Raw ?? false}";
        var loaded = await LoadWindowAsync(scope, call, docId, anchorIds, neighborsCount, sameCallKey, ct)
            .ConfigureAwait(false);
        if (loaded.Error is not null)
        {
            return loaded.Error;
        }

        var claimsByChunk = await LoadClaimsAsync(scope, call, docId, loaded.OrderedAnchors, ct).ConfigureAwait(false);
        var anchors = await BuildAnchorItemsAsync(scope, call, docId, loaded.OrderedAnchors, claimsByChunk, ct)
            .ConfigureAwait(false);
        var neighbors = await BuildNeighborItemsAsync(scope, docId, loaded.Window, anchors.AnchorSet, ct)
            .ConfigureAwait(false);

        EmitClaimMetrics(anchors.ClaimedCount, anchors.SeenCount);
        return Serialize(new
        {
            status = "ok",
            n = anchors.FirstEntry.IdNumber,
            documentId = RetrievalToolSupport.IdString(docId),
            chunkId = RetrievalToolSupport.IdString(anchors.FirstEntry.ChunkId),
            chunkNo = anchors.FirstEntry.ChunkNo,
            fileName = anchors.FirstEntry.FileName,
            heading = anchors.FirstEntry.Heading,
            content = anchors.Items.Count == 1 ? anchors.FirstItemContent : null,
            items = anchors.Items,
            neighbors,
            claims = anchors.FlatClaims,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    /// <summary>校验文档 ID、锚点 ID 列表与邻域数量，任何一项非法即返回参数错误信封。</summary>
    private static bool TryValidate(AiReadChunkCall call, out long docId, out List<long> anchorIds, out string? error)
    {
        if (!RetrievalToolSupport.TryParsePositiveId(call.DocumentId, out docId))
        {
            anchorIds = [];
            error = Error("invalid_argument", "documentId 必须是正整数字符串");
            return false;
        }

        if (!RetrievalToolSupport.TryParseAnchorIds(call.AnchorChunkIds, out var parsedIds, out error))
        {
            anchorIds = [];
            return false;
        }

        if (call.NumberNeighbors is < 0 or > RetrievalToolSupport.MaxNeighborCount)
        {
            anchorIds = [];
            error = Error("invalid_argument", "numberNeighbors 必须在 0~20 之间");
            return false;
        }

        anchorIds = parsedIds;
        error = null;
        return true;
    }

    /// <summary>读取分段窗口：服务缺失、重复调用、预算耗尽与端口异常各自回落对应信封。</summary>
    private async Task<(IReadOnlyList<AiDocumentChunkReadResult> Window,
        IReadOnlyList<AiDocumentChunkReadResult> OrderedAnchors, string? Error)> LoadWindowAsync(AiTurnToolScope scope,
        AiReadChunkCall call, long docId, List<long> anchorIds, int neighborsCount, string sameCallKey,
        CancellationToken ct)
    {
        if (_documentReader is null)
        {
            return ([], [], Error("error", "知识文档读取服务当前不可用，请稍后重试"));
        }

        if (!scope.Retrieval.TryBeginSameCall(sameCallKey, call.Budget.MaxSameCall))
        {
            return ([], [], BlockedEnvelope("retrieval_repeat_blocked", "相同分段窗口的精读调用已达上限；请勿重复读取。"));
        }

        if (RetrievalToolSupport.CheckBudget(scope, call.Budget) is { } budgetReject)
        {
            return ([], [], budgetReject);
        }

        IReadOnlyList<AiDocumentChunkReadResult> window;
        try
        {
            window = await _documentReader.ReadChunksWindowAsync(scope.UserId, docId, anchorIds, neighborsCount,
                call.KnowledgeIds, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogReadWindowFailed(logger, ex, docId);
            return ([], [], Error("error", "分段窗口读取失败，请稍后重试"));
        }

        if (window.Count == 0)
        {
            return ([], [], Error("not_found", "分段不存在、未就绪或当前用户无权读取"));
        }

        scope.Retrieval.MarkSearchStarted();
        var windowByChunk = window.ToDictionary(item => item.ChunkId);
        var orderedAnchors = anchorIds.Where(windowByChunk.ContainsKey).Select(id => windowByChunk[id]).ToList();
        if (orderedAnchors.Count == 0)
        {
            return ([], [], Error("not_found", "锚点分段不存在、未就绪或当前用户无权读取"));
        }

        return (window, orderedAnchors, null);
    }

    /// <summary>预载锚点分段的 Claim；raw 模式或端口缺失时为空表，失败降级为空表。</summary>
    private async Task<Dictionary<long, List<KnowledgeClaimItem>>> LoadClaimsAsync(AiTurnToolScope scope,
        AiReadChunkCall call, long docId, IReadOnlyList<AiDocumentChunkReadResult> orderedAnchors,
        CancellationToken ct)
    {
        var claimsByChunk = new Dictionary<long, List<KnowledgeClaimItem>>();
        if ((call.Raw ?? false) || _claimReader is null)
        {
            return claimsByChunk;
        }

        try
        {
            var claims = await _claimReader.ListByChunksAsync(new KnowledgeClaimQuery(scope.UserId,
                call.KnowledgeIds, [docId], orderedAnchors.Select(item => item.ChunkId).ToArray(), MaxToolClaims),
                ct);
            foreach (var claim in claims)
            {
                if (!claimsByChunk.TryGetValue(claim.ChunkId, out var list))
                {
                    claimsByChunk[claim.ChunkId] = list = [];
                }

                list.Add(claim);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogClaimLoadFailed(logger, ex, docId);
        }

        return claimsByChunk;
    }

    /// <summary>投影锚点分段：新内容按 Claim 优先（无 Claim 回退原文），重复内容只给指针。</summary>
    private async Task<AnchorProjection> BuildAnchorItemsAsync(AiTurnToolScope scope, AiReadChunkCall call, long docId,
        IReadOnlyList<AiDocumentChunkReadResult> orderedAnchors,
        Dictionary<long, List<KnowledgeClaimItem>> claimsByChunk, CancellationToken ct)
    {
        var rawValue = call.Raw ?? false;
        var anchorSet = new HashSet<long>(orderedAnchors.Select(item => item.ChunkId));
        var items = new List<object>(orderedAnchors.Count);
        var flatClaims = new List<object>();
        var claimedCount = 0;
        var seenCount = 0;
        AiRetrievalLedgerEntry? firstEntry = null;
        string? firstItemContent = null;
        foreach (var chunk in orderedAnchors)
        {
            var content = await MaskAsync(chunk.Content, ct);
            var fileName = await MaskAsync(chunk.FileName, ct);
            var heading = await MaskAsync(chunk.Heading, ct);
            var registered = scope.Retrieval.RegisterRead(chunk.ChunkId, docId, chunk.KnowledgeId, chunk.KnowledgeName,
                chunk.ChunkNo, fileName, chunk.DocumentCode, heading, content);
            var entry = registered.Entry;
            scope.Retrieval.MarkRead(chunk.ChunkId);
            if (firstEntry is null)
            {
                firstEntry = entry;
            }

            var chunkClaims = !rawValue && registered.IsNewContent && claimsByChunk.TryGetValue(chunk.ChunkId, out var found)
                ? found
                : [];
            if (!registered.IsNewContent)
            {
                seenCount++;
                items.Add(new
                {
                    n = entry.IdNumber,
                    seen = true,
                    documentId = RetrievalToolSupport.IdString(docId),
                    chunkId = RetrievalToolSupport.IdString(chunk.ChunkId),
                    chunkNo = chunk.ChunkNo,
                    fileName,
                    heading,
                    content = (string?)null,
                    claims = (object?)null,
                    pointer = $"正文已在前序工具结果中下发，请引用 [ID:{entry.IdNumber}]"
                });
                continue;
            }

            if (chunkClaims.Count > 0)
            {
                var views = await ProjectClaimsAsync(entry, chunk, chunkClaims, ct).ConfigureAwait(false);
                claimedCount += views.Count;
                flatClaims.AddRange(views);
                items.Add(new
                {
                    n = entry.IdNumber,
                    seen = false,
                    documentId = RetrievalToolSupport.IdString(docId),
                    chunkId = RetrievalToolSupport.IdString(chunk.ChunkId),
                    chunkNo = chunk.ChunkNo,
                    fileName,
                    heading,
                    content = (string?)null,
                    claims = (object)views,
                    page = chunk.Page,
                    @ref = $"[ID:{entry.IdNumber}]"
                });
            }
            else
            {
                if (items.Count == 0)
                {
                    firstItemContent = content;
                }

                items.Add(new
                {
                    n = entry.IdNumber,
                    seen = false,
                    documentId = RetrievalToolSupport.IdString(docId),
                    chunkId = RetrievalToolSupport.IdString(chunk.ChunkId),
                    chunkNo = chunk.ChunkNo,
                    fileName,
                    heading,
                    content,
                    claims = (object?)null,
                    page = chunk.Page,
                    @ref = $"[ID:{entry.IdNumber}]"
                });
            }
        }

        return new AnchorProjection(items, flatClaims, anchorSet, claimedCount, seenCount, firstEntry!,
            firstItemContent);
    }

    /// <summary>把分段 Claim 投影为下发视图（exact 才输出引文，ref 指向入账编号）。</summary>
    private async Task<List<object>> ProjectClaimsAsync(AiRetrievalLedgerEntry entry,
        AiDocumentChunkReadResult chunk, List<KnowledgeClaimItem> chunkClaims, CancellationToken ct)
    {
        var claimViews = new List<object>(chunkClaims.Count);
        foreach (var claim in chunkClaims)
        {
            var statement = await MaskAsync(claim.Statement, ct);
            var quote = string.Equals(claim.QuoteStatus, AiKnowledgeClaimQuoteStatus.Exact, StringComparison.Ordinal)
                ? await MaskAsync(claim.Quote, ct)
                : null;
            claimViews.Add(RetrievalToolSupport.ClaimView(statement, quote, claim.QuoteStatus, entry.IdNumber,
                chunk.ChunkId));
        }

        return claimViews;
    }

    /// <summary>投影邻域分段摘要：只截断下发，不参与锚点编号口径。</summary>
    private async Task<List<object>> BuildNeighborItemsAsync(AiTurnToolScope scope, long docId,
        IReadOnlyList<AiDocumentChunkReadResult> window, HashSet<long> anchorSet, CancellationToken ct)
    {
        var neighborItems = new List<object>();
        foreach (var chunk in window.Where(item => !anchorSet.Contains(item.ChunkId)))
        {
            var content = await MaskAsync(chunk.Content, ct);
            var fileName = await MaskAsync(chunk.FileName, ct);
            var heading = await MaskAsync(chunk.Heading, ct);
            var registered = scope.Retrieval.RegisterRead(chunk.ChunkId, docId, chunk.KnowledgeId, chunk.KnowledgeName,
                chunk.ChunkNo, fileName, chunk.DocumentCode, heading, content);
            neighborItems.Add(new
            {
                n = registered.Entry.IdNumber,
                seen = !registered.IsNewContent,
                chunkId = RetrievalToolSupport.IdString(chunk.ChunkId),
                chunkNo = chunk.ChunkNo,
                fileName,
                heading,
                content = registered.IsNewContent
                    ? (content.Length <= NeighborContentChars ? content : content[..NeighborContentChars])
                    : null,
                @ref = $"[ID:{registered.Entry.IdNumber}]"
            });
        }

        return neighborItems;
    }

    private static void EmitClaimMetrics(int claimedCount, int seenCount)
    {
        if (claimedCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.ReadChunkToolName, "claimed");
        }

        if (seenCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.ReadChunkToolName, "seen");
        }
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private sealed record AnchorProjection(
        List<object> Items,
        List<object> FlatClaims,
        HashSet<long> AnchorSet,
        int ClaimedCount,
        int SeenCount,
        AiRetrievalLedgerEntry FirstEntry,
        string? FirstItemContent);

    private sealed class Carrier(ReadChunkRetrievalTool owner, AiRetrievalToolContext context)
    {
        public async Task<string> Invoke(string? documentId = null, IReadOnlyList<string>? anchorChunkIds = null,
            int? numberNeighbors = null, bool? raw = null, string? intent = null, CancellationToken ct = default)
        {
            var call = new AiReadChunkCall(context.Scope, context.AgentId, context.AgentVersionId,
                context.KnowledgeIds, context.Config, context.Budget, documentId, anchorChunkIds, numberNeighbors,
                raw, intent);
            return await owner.ReadChunkAsync(call, ct).ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "分段窗口读取失败（documentId={DocumentId}），回错误信封")]
        public static partial void LogReadWindowFailed(ILogger logger, Exception exception, long documentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取精读窗口 Claim 失败（documentId={DocumentId}），回退原文")]
        public static partial void LogClaimLoadFailed(ILogger logger, Exception exception, long documentId);
    }
}
