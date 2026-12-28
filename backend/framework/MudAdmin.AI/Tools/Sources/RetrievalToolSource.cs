using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 知识检索工具来源（Agentic 模式）：<c>search_knowledge</c> / <c>read_chunk</c> /
/// <c>list_documents</c> / <c>grep_chunks</c> / <c>search_metadata</c>。
/// <para>
/// 仅在真实对话构建且有效检索模式为 agentic、部署总闸开启、智能体绑定库非空时产出；
/// 命中统一写入本轮 <see cref="AiRetrievalLedger"/> 并分配稳定编号，脱敏在源内完成。
/// </para>
/// </summary>
internal sealed partial class RetrievalToolSource(
    IEnumerable<IKnowledgeRetriever> knowledgeRetrievers,
    IEnumerable<IAiKnowledgeDocumentReader> documentReaders,
    IEnumerable<IAiKnowledgeGrepReader> grepReaders,
    IEnumerable<IAiKnowledgeMetadataSearcher> metadataSearchers,
    IEnumerable<IAiKnowledgeClaimReader> claimReaders,
    IAiContentMasker contentMasker,
    IOptionsMonitor<AiOptions> options,
    ILogger<RetrievalToolSource> logger) : IAiToolSource
{
    /// <summary>检索请求默认上下文上限（与契约默认值一致）。</summary>
    public const int DefaultMaxContextChars = 24_000;

    /// <summary>列文档单次上限。</summary>
    public const int MaxListLimit = 20;

    /// <summary>全文定位单次命中上限（与读取端护栏一致）。</summary>
    public const int MaxGrepLimit = RetrievalToolSupport.MaxGrepLimit;

    /// <summary>元数据筛选单次返回上限。</summary>
    public const int DefaultMetadataLimit = RetrievalToolSupport.DefaultMetadataLimit;

    private const int NeighborContentChars = 300;
    private const int MaxToolClaims = 60;

    private readonly IAiKnowledgeDocumentReader? _documentReader = documentReaders.FirstOrDefault();
    private readonly IAiKnowledgeGrepReader? _grepReader = grepReaders.FirstOrDefault();
    private readonly IAiKnowledgeMetadataSearcher? _metadataSearcher = metadataSearchers.FirstOrDefault();
    private readonly IAiKnowledgeClaimReader? _claimReader = claimReaders.FirstOrDefault();

    public string Key => "retrieval";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var config = context.Knowledge;
        var mode = AiRetrievalModes.Normalize(context.RetrievalMode ?? config?.RetrievalMode);
        var knowledgeIds = context.KnowledgeIds;
        // 生效（经全局硬上限钳制）的轮次预算：占位与真实挂载共用同一口径，
        // 避免描述文案仍写中等档名义轮次而与实际可用轮次漂移。
        var budget = IsAgenticEligible(mode, config, knowledgeIds)
            ? AiAgenticBudget.Create(context.AgenticDepth ?? config.AgenticDepth, options.CurrentValue, logger)
            : null;

        if (context.TurnScope is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>(Placeholders(
                    budget?.MaxRounds ?? Math.Max(1, options.CurrentValue.Rag.Agentic.DepthBudgets.Medium.MaxRounds))
                .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
                .ToList());
        }

        if (budget is null)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }
        var descriptions = Descriptions(budget.MaxRounds);
        var searchDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.SearchKnowledgeToolName,
            descriptions.search);
        var readDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.ReadChunkToolName, descriptions.readChunk);
        var listDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.ListDocumentsToolName,
            descriptions.listDocuments);
        var grepChunksDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.GrepChunksToolName,
            descriptions.grepChunks);
        var searchMetadataDescriptor = AiToolDescriptors.Retrieval(AiToolCatalog.SearchMetadataToolName,
            descriptions.searchMetadata);
        var methods = new RetrievalToolSupport.FunctionMethods(
            async (question, topK, intent, callCt) =>
                await SearchAsync(context.TurnScope, context.AgentId, context.AgentVersionId, knowledgeIds,
                    config, budget, question, topK, intent, callCt),
            async (documentId, anchorChunkIds, numberNeighbors, raw, intent, callCt) =>
                await ReadChunkAsync(context.TurnScope, budget, knowledgeIds, documentId, anchorChunkIds,
                    numberNeighbors, raw, intent, callCt),
            async (knowledgeId, pattern, isRegex, limit, intent, callCt) =>
                await GrepChunksAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, pattern,
                    isRegex, limit, intent, callCt),
            async (knowledgeId, conditions, logic, limit, intent, callCt) =>
                await SearchMetadataAsync(context.TurnScope, budget, knowledgeIds, knowledgeId, conditions,
                    logic, limit, intent, callCt),
            (_, _, _, _, _, _) => throw new NotSupportedException(),
            (_, _, _, _, _, _) => throw new NotSupportedException(),
            (_, _, _, _, _, _) => throw new NotSupportedException());
        var items = new List<AiToolFunction>
        {
            new(searchDescriptor, RetrievalToolSupport.CreateFunction(methods, "SearchKnowledge",
                AiToolCatalog.SearchKnowledgeToolName, descriptions.search)),
            new(readDescriptor, RetrievalToolSupport.CreateFunction(methods, "ReadChunk",
                AiToolCatalog.ReadChunkToolName, descriptions.readChunk)),
            new(listDescriptor, AIFunctionFactory.Create(
                (Func<CancellationToken, Task<string>>)(async callCt =>
                    await ListDocumentsAsync(context.TurnScope, budget, knowledgeIds, callCt)),
                AiToolCatalog.ListDocumentsToolName, descriptions.listDocuments)),
            new(grepChunksDescriptor, RetrievalToolSupport.CreateFunction(methods, "GrepChunks",
                AiToolCatalog.GrepChunksToolName, descriptions.grepChunks)),
            new(searchMetadataDescriptor, RetrievalToolSupport.CreateFunction(methods, "SearchMetadata",
                AiToolCatalog.SearchMetadataToolName, descriptions.searchMetadata))
        };
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(items
            .Where(item => AiToolSnapshotNames.IsSelected(context.Skills, item.Descriptor.Name))
            .ToList());
    }

    /// <summary>按预算生成五个检索工具的说明文案（轮次上限对模型可见，便于其规划多步检索）。</summary>
    internal static (string search, string readChunk, string listDocuments, string grepChunks,
        string searchMetadata) Descriptions(int maxRounds)
        => (
            "在多步检索模式下检索当前智能体绑定的知识库，返回带稳定编号 [ID:n] 的命中片段与 Claim 区块"
            + "（claim 含 statement、exact quote 与 ref，重复下发命中的 seen=true 只给指针）。"
            + "入参 intent 说明本次检索目的（1~300 字符），每轮至多 " + Math.Max(1, maxRounds)
            + " 轮；需要细节时用 read_chunk 精读。不要重复提交相同查询与 intent。",
            "按锚点分段窗口精读：入参 documentId、anchorChunkIds（1~20 个分段 ID 字符串）、numberNeighbors（0~20，"
            + "默认 0）、raw（默认 false 时 Claim 优先返回 statement+quote+ref，无 Claim 回退原文；true 返回原文）"
            + "与 intent（本次精读目的，可省略）。重复正文返回 seen=true 与引用指针。",
            "列出当前用户在这些知识库中有权查看的已就绪文档（最多 20 条），"
            + "用于在检索前确认资料范围。",
            "在用户有权查看的分段正文中做定位：支持子串（isRegex=false）、简单 | 分支、字符类与简单量词等线性安全正则；"
            + "禁止环视、反向引用与原子组。返回命中位置与带 [ID:n] 的上下文片段；入参 intent 说明定位目的。",
            "按知识库声明的元数据字段结构化过滤文档（conditions 为 {key,op,value} 列表，logic 取 and/or），"
            + "只收窄可见范围，不放宽权限；库未声明元数据字段时返回 applied=false。"
        );

    private async Task<string> SearchAsync(AiTurnToolScope scope, long agentId, long agentVersionId,
        IReadOnlyList<long> knowledgeIds, AiAgentKnowledgeConfig config, AiAgenticBudget budget,
        string? question, int? topK, string? intent, CancellationToken ct)
    {
        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent,
            options.CurrentValue.Rag.Judge.IntentRequired, question);
        if (intentError is not null)
        {
            return intentError;
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            return Error("error", "检索问题不能为空");
        }

        var normalized = question.Trim();
        if (!scope.Retrieval.TryBeginSameCall($"search_knowledge|{intentValue}|{normalized}|{topK}", budget.MaxSameCall))
        {
            return BlockedEnvelope("retrieval_repeat_blocked",
                "相同问题与 intent 的检索调用已达上限；请基于已有命中继续推理或收口，不要重复检索。");
        }

        if (budget.IsExhausted(scope.Retrieval.SearchCallCount, scope.Retrieval.TotalChars)
            || scope.Retrieval.IsWallClockExceeded(budget.MaxWallClock))
        {
            return BlockedEnvelope("retrieval_budget_exhausted",
                "本轮检索预算已用完；请基于已检索到的内容回答，或说明资料不足以得出结论。");
        }

        var retriever = knowledgeRetrievers.FirstOrDefault();
        if (retriever is null)
        {
            return Error("error", "知识检索服务当前不可用，请稍后重试");
        }

        scope.Retrieval.MarkSearchStarted();
        var effectiveConfig = topK is > 0 ? config with { TopK = Math.Clamp(topK.Value, 1, 50) } : config;
        try
        {
            var result = await retriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                scope.UserId, agentId, agentVersionId, normalized, knowledgeIds, effectiveConfig,
                DefaultMaxContextChars, JudgeIntent: intentValue), ct);

            AiKnowledgeMetrics.AgenticRoundCount.Add(1,
                new KeyValuePair<string, object?>("agentId", agentId),
                new KeyValuePair<string, object?>("depth", budget.Depth));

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

            scope.Retrieval.CompleteSearchCall(newContentCount > 0);
            var claims = await BuildClaimsBlockAsync(scope.UserId, knowledgeIds, entryByChunk, ct).ConfigureAwait(false);
            if (claims.Count > 0)
            {
                AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.SearchKnowledgeToolName, "claimed");
            }

            if (seenCount > 0)
            {
                AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.SearchKnowledgeToolName, "seen");
            }

            var status = hits.Count == 0 ? "no_hit" : "ok";
            var hint = RetrievalToolSupport.AppendWatchdog(RetrievalToolSupport.HintPrefix, scope.Retrieval, hits.Count > 0);
            return Serialize(new
            {
                status,
                claims,
                hits,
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
            Log.LogRetrievalSearchFailed(logger, ex, agentId, agentVersionId);
            return Error("error", "知识检索失败，请稍后重试或换一种问法");
        }
    }

    private async Task<string> ReadChunkAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? documentId, IReadOnlyList<string>? anchorChunkIds,
        int? numberNeighbors, bool? raw, string? intent, CancellationToken ct)
    {
        if (!RetrievalToolSupport.TryParsePositiveId(documentId, out var docId))
        {
            return Error("invalid_argument", "documentId 必须是正整数字符串");
        }

        if (!RetrievalToolSupport.TryParseAnchorIds(anchorChunkIds, out var anchorIds, out var anchorError))
        {
            return anchorError!;
        }

        if (numberNeighbors is < 0 or > RetrievalToolSupport.MaxNeighborCount)
        {
            return Error("invalid_argument", "numberNeighbors 必须在 0~20 之间");
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent, required: false, fallback: null);
        if (intentError is not null)
        {
            return intentError;
        }

        if (_documentReader is null)
        {
            return Error("error", "知识文档读取服务当前不可用，请稍后重试");
        }

        var neighborsCount = Math.Clamp(numberNeighbors ?? 0, 0, RetrievalToolSupport.MaxNeighborCount);
        var rawValue = raw ?? false;
        var anchorKey = string.Join(",", anchorIds);
        if (!scope.Retrieval.TryBeginSameCall(
                $"read_chunk|{intentValue}|{docId}|{anchorKey}|{neighborsCount}|{rawValue}", budget.MaxSameCall))
        {
            return BlockedEnvelope("retrieval_repeat_blocked", "相同分段窗口的精读调用已达上限；请勿重复读取。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            return budgetReject;
        }

        IReadOnlyList<AiDocumentChunkReadResult> window;
        try
        {
            window = await _documentReader.ReadChunksWindowAsync(scope.UserId, docId, anchorIds, neighborsCount,
                knowledgeIds, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogReadWindowFailed(logger, ex, docId);
            return Error("error", "分段窗口读取失败，请稍后重试");
        }

        if (window.Count == 0)
        {
            return Error("not_found", "分段不存在、未就绪或当前用户无权读取");
        }

        scope.Retrieval.MarkSearchStarted();
        var anchorSet = new HashSet<long>(anchorIds);
        var windowByChunk = window.ToDictionary(item => item.ChunkId);
        var orderedAnchors = anchorIds.Where(windowByChunk.ContainsKey).Select(id => windowByChunk[id]).ToList();
        if (orderedAnchors.Count == 0)
        {
            return Error("not_found", "锚点分段不存在、未就绪或当前用户无权读取");
        }

        var claimsByChunk = new Dictionary<long, List<KnowledgeClaimItem>>();
        if (!rawValue && _claimReader is not null)
        {
            try
            {
                var claims = await _claimReader.ListByChunksAsync(new KnowledgeClaimQuery(scope.UserId, knowledgeIds,
                    [docId], orderedAnchors.Select(item => item.ChunkId).ToArray(), MaxToolClaims), ct);
                foreach (var claim in claims)
                {
                    if (!claimsByChunk.TryGetValue(claim.ChunkId, out var list))
                    {
                        claimsByChunk[claim.ChunkId] = list = new List<KnowledgeClaimItem>();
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
        }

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

                claimedCount += claimViews.Count;
                flatClaims.AddRange(claimViews);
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
                    claims = (object)claimViews,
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

        if (claimedCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.ReadChunkToolName, "claimed");
        }

        if (seenCount > 0)
        {
            AiKnowledgeMetrics.OnClaimsServed(AiToolCatalog.ReadChunkToolName, "seen");
        }

        return Serialize(new
        {
            status = "ok",
            n = firstEntry!.IdNumber,
            documentId = RetrievalToolSupport.IdString(docId),
            chunkId = RetrievalToolSupport.IdString(firstEntry.ChunkId),
            chunkNo = firstEntry.ChunkNo,
            fileName = firstEntry.FileName,
            heading = firstEntry.Heading,
            content = items.Count == 1 ? firstItemContent : null,
            items,
            neighbors = neighborItems,
            claims = flatClaims,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private async Task<string> ListDocumentsAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, CancellationToken ct)
    {
        if (_documentReader is null)
        {
            return Error("error", "知识文档读取服务当前不可用，请稍后重试");
        }

        if (!scope.Retrieval.TryBeginSameCall("list_documents", budget.MaxSameCall))
        {
            return BlockedEnvelope("retrieval_repeat_blocked", "文档清单每轮只需读取一次。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var documents = await _documentReader.ListVisibleDocumentsAsync(scope.UserId, knowledgeIds, MaxListLimit, ct);
        var items = new List<object>(documents.Count);
        foreach (var document in documents)
        {
            items.Add(new
            {
                documentId = RetrievalToolSupport.IdString(document.DocumentId),
                knowledgeId = RetrievalToolSupport.IdString(document.KnowledgeId),
                fileName = await MaskAsync(document.FileName, ct),
                documentCode = document.DocumentCode,
                chunkCount = document.ChunkCount,
                indexedAt = document.IndexedAtUtc
            });
        }

        return Serialize(new { status = "ok", documents = items, hint = RetrievalToolSupport.HintPrefix });
    }

    private async Task<string> GrepChunksAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? knowledgeId, string? pattern, bool? isRegex, int? limit,
        string? intent, CancellationToken ct)
    {
        if (_grepReader is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "error");
            return Error("error", "知识全文定位服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(knowledgeId, knowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "forbidden");
            return reject!;
        }

        var normalizedPattern = pattern?.Trim();
        if (string.IsNullOrEmpty(normalizedPattern))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "blocked");
            return BlockedEnvelope("invalid_argument", "pattern 不能为空");
        }

        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent,
            options.CurrentValue.Rag.Judge.IntentRequired, normalizedPattern);
        if (intentError is not null)
        {
            return intentError;
        }

        var effectiveIsRegex = isRegex ?? false;
        var effectiveLimit = Math.Clamp(limit ?? MaxGrepLimit, 1, MaxGrepLimit);
        var callKey = $"grep_chunks|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedPattern}|"
            + $"{effectiveIsRegex}|{effectiveLimit}";
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一全文定位参数每轮调用已达上限。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "blocked");
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var result = await _grepReader.GrepAsync(new AiKnowledgeGrepQuery(scope.UserId, effectiveKnowledgeId.Value,
            normalizedPattern, effectiveIsRegex, effectiveLimit), ct);
        if (!result.Compiled)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, result.Status);
            var mappedCode = result.ErrorCode switch
            {
                AiKnowledgeGrepErrorCodes.RegexUnsupported => AiKnowledgeGrepErrorCodes.RegexUnsupported,
                AiKnowledgeGrepErrorCodes.RegexBlocked => AiKnowledgeGrepErrorCodes.RegexBlocked,
                _ => result.ErrorCode
            };
            var message = mappedCode switch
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
                code = mappedCode ?? result.Status,
                errorCode = mappedCode,
                message,
                scannedChunks = result.ScannedChunks,
                hint = RetrievalToolSupport.HintPrefix
            });
        }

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

        AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.GrepChunksToolName, "ok");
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

    private async Task<string> SearchMetadataAsync(AiTurnToolScope scope, AiAgenticBudget budget,
        IReadOnlyList<long> knowledgeIds, string? knowledgeId, IReadOnlyList<AiMetadataFilterCondition>? conditions,
        string? logic, int? limit, string? intent, CancellationToken ct)
    {
        if (_metadataSearcher is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.SearchMetadataToolName, "error");
            return Error("error", "知识元数据筛选服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(knowledgeId, knowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.SearchMetadataToolName, "forbidden");
            return reject!;
        }

        if (RetrievalToolSupport.CheckBudget(scope, budget) is { } budgetReject)
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.SearchMetadataToolName, "blocked");
            return budgetReject;
        }

        var normalizedLogic = string.Equals(logic, "or", StringComparison.OrdinalIgnoreCase) ? "or" : "and";
        var filter = new AiMetadataFilter(conditions ?? [], normalizedLogic);
        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(intent, required: false,
            fallback: string.Join(" ", filter.Conditions.Select(item => item.Key)));
        if (intentError is not null)
        {
            return intentError;
        }

        var effectiveLimit = Math.Clamp(limit ?? DefaultMetadataLimit, 1, MaxGrepLimit);
        var serializedConditions = filter.Conditions.Select(item => $"{item.Key}{item.Op}{item.Value ?? ""}");
        var callKey = $"search_metadata|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedLogic}|{effectiveLimit}|"
            + string.Join("|", serializedConditions);
        if (!scope.Retrieval.TryBeginSameCall(callKey, budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.SearchMetadataToolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一元数据筛选参数每轮调用已达上限。");
        }

        scope.Retrieval.MarkSearchStarted();
        var result = await _metadataSearcher.SearchAsync(new AiKnowledgeMetadataSearchQuery(scope.UserId,
            effectiveKnowledgeId.Value, filter, effectiveLimit), ct);
        var documents = new List<object>(result.Documents.Count);
        foreach (var document in result.Documents)
        {
            documents.Add(new
            {
                documentId = RetrievalToolSupport.IdString(document.DocumentId),
                fileName = await MaskAsync(document.FileName, ct),
                documentCode = document.DocumentCode,
                metaFields = document.MetaFields
            });
        }

        AiKnowledgeMetrics.OnNavigateCall(AiToolCatalog.SearchMetadataToolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = RetrievalToolSupport.IdString(effectiveKnowledgeId.Value),
            applied = result.Applied,
            message = result.Message,
            documents,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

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

    /// <summary>
    /// Agentic 挂载判定：有效检索模式为 agentic、部署总闸开启、智能体绑定库非空且允许召回。
    /// 占位路径与真实构建共用，保证两条路径的轮次预算口径一致。
    /// </summary>
    private bool IsAgenticEligible(string mode, AiAgentKnowledgeConfig? config, IReadOnlyList<long>? knowledgeIds)
        => string.Equals(mode, AiRetrievalModes.Agentic, StringComparison.Ordinal)
           && options.CurrentValue.Rag.AgenticRetrievalEnabled
           && config is not null
           && config.RecallEnabled
           && knowledgeIds is { Count: > 0 };

    private IReadOnlyList<AiToolFunction> Placeholders(int maxRounds)
    {
        var descriptions = Descriptions(maxRounds);
        return
        [
            new(AiToolDescriptors.Retrieval(AiToolCatalog.SearchKnowledgeToolName, descriptions.search),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.SearchKnowledgeToolName, descriptions.search)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.ReadChunkToolName, descriptions.readChunk),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.ReadChunkToolName, descriptions.readChunk)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.ListDocumentsToolName, descriptions.listDocuments),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.ListDocumentsToolName, descriptions.listDocuments)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.GrepChunksToolName, descriptions.grepChunks),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.GrepChunksToolName, descriptions.grepChunks)),
            new(AiToolDescriptors.Retrieval(AiToolCatalog.SearchMetadataToolName, descriptions.searchMetadata),
                AIFunctionFactory.Create((Func<Task<string>>)(() => Task.FromResult(string.Empty)),
                    AiToolCatalog.SearchMetadataToolName, descriptions.searchMetadata))
        ];
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Agentic 知识检索失败，已回错误信封（agentId={AgentId}, versionId={AgentVersionId}）")]
        public static partial void LogRetrievalSearchFailed(ILogger logger, Exception exception,
            long agentId, long agentVersionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "分段窗口读取失败（documentId={DocumentId}），回错误信封")]
        public static partial void LogReadWindowFailed(ILogger logger, Exception exception, long documentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取精读窗口 Claim 失败（documentId={DocumentId}），回退原文")]
        public static partial void LogClaimLoadFailed(ILogger logger, Exception exception, long documentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索结果附加 Claim 区块失败，仅返回命中片段")]
        public static partial void LogClaimBlockFailed(ILogger logger, Exception exception);
    }
}
