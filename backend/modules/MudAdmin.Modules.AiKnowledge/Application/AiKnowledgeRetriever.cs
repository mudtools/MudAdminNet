using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>
/// 知识检索实现。
/// <para>
/// <b>权限口径</b>：知识库是资源级授权对象。检索前先按当前用户的 <c>read</c> 可见性收紧
/// Agent 绑定的知识库集合，再进入召回；上下文与引用均由同一批可见目标产生，避免
/// "列表不可见但对话可读"的越权。历史会话引用另由 <c>IAiCitationAccessChecker</c> 复核。
/// </para>
/// <para>
/// <b>召回链路</b>：向量召回（多模型/多存储）+ 关键词召回（本地分段 LIKE 粗筛后内存打分）
/// 一并进入 RRF 融合；智能体配置了 Rerank 模型且总开关开启时，对融合后的候选做重排，
/// 未配置、模型不可用或调用失败均降级为融合原顺序。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeRetriever(
    IAiKnowledgeRepository repository,
    IAiKnowledgeCatalog knowledgeCatalog,
    IAiModelCatalog modelCatalog,
    IEmbeddingClient embeddingClient,
    IRerankClient rerankClient,
    IAiVectorStoreResolver vectorStoreResolver,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeRetriever> logger) : IKnowledgeRetriever, IAiKnowledgePreviewer
{
    public async Task<AiKnowledgePreviewVo> PreviewAsync(AiKnowledgePreviewBo request,
        CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var result = await RetrieveAsync(new AiKnowledgeRetrievalRequest(
            0,
            0,
            0,
            request.Query,
            request.KnowledgeIds,
            new AiAgentKnowledgeConfig(true, request.TopK, request.Threshold, null, false, null,
                request.RerankModelKey),
            12_000), ct);
        var citationChunkIds = result.Citations.Select(citation => citation.ChunkId).Distinct().ToArray();
        IReadOnlyList<AiKnowledgeCitationRow> rows = citationChunkIds.Length == 0
            ? []
            : await repository.ListReadyCitationRowsAsync(citationChunkIds, ct);
        var rowMap = rows.ToDictionary(row => row.ChunkId);
        var items = result.Citations
            .Select(citation =>
            {
                rowMap.TryGetValue(citation.ChunkId, out var row);
                return new AiKnowledgePreviewItem(citation.KnowledgeId, citation.KnowledgeName,
                    citation.DocumentId, citation.FileName, citation.ChunkId, citation.ChunkNo,
                    citation.Snippet, citation.Score,
                    row?.StartPosition ?? 0, row?.EndPosition ?? 0, row?.Heading, row?.Page);
            })
            .ToArray();
        return new AiKnowledgePreviewVo(items, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
    }

    public async Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0 || string.IsNullOrWhiteSpace(request.Question))
        {
            return Empty();
        }
        if (!double.IsFinite(request.Config.Threshold) || request.Config.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识检索阈值配置无效");
        }
        var visibleKnowledgeIds = await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => knowledgeIds.Contains(a.Id))
            .ToListAsync(a => a.Id, ct);
        if (visibleKnowledgeIds.Count == 0)
        {
            return Empty();
        }
        var unavailable = await knowledgeCatalog.FindUnavailableAsync(visibleKnowledgeIds, ct);
        if (unavailable.Count > 0)
        {
            throw new ServiceException($"智能体绑定的知识库不可用：{string.Join("、", unavailable)}");
        }
        var topK = Math.Clamp(request.Config.TopK, 1, 100);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(ragOptions.Value.RetrievalTimeoutSeconds, 1, 120)));
        var targets = await repository.ListRetrievalTargetsAsync(visibleKnowledgeIds, timeout.Token);
        if (targets.Count == 0)
        {
            return Empty();
        }
        var rankings = new List<IReadOnlyList<AiVectorMatch>>();
        var queryVectors = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        var models = await modelCatalog.ListAsync(targets.Select(a => a.Target.EmbeddingModelKey).Distinct().ToArray(),
            timeout.Token);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        foreach (var modelGroup in targets.GroupBy(a => a.Target.EmbeddingModelKey))
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (!modelMap.TryGetValue(modelGroup.Key, out var model) || !model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("知识库 Embedding 模型不可用");
            }
            var embedded = await embeddingClient.EmbedAsync(modelGroup.Key, [request.Question], timeout.Token);
            if (embedded.Vectors.Count != 1 || embedded.Vectors[0].Length != model.Dimension)
            {
                throw new ServiceException("Embedding 返回维度与知识库配置不一致");
            }
            queryVectors[modelGroup.Key] = embedded.Vectors[0];
            foreach (var storeGroup in modelGroup.GroupBy(a => (a.Target.Provider, a.Target.Collection,
                         a.Target.Dimension)))
            {
                var first = storeGroup.First();
                if (first.Target.Dimension != model.Dimension)
                {
                    throw new ServiceException("知识向量维度与冻结目标不一致");
                }
                try
                {
                    var store = await vectorStoreResolver.ResolveAsync(first.Target, timeout.Token);
                    var generations = storeGroup.ToDictionary(a => a.DocumentId, a => a.Generation);
                    var found = await store.SearchAsync(first.Target.Collection, embedded.Vectors[0], topK,
                        new AiVectorFilter(storeGroup.Select(a => a.KnowledgeId).Distinct().ToArray(),
                            generations.Keys.ToArray(), generations), timeout.Token);
                    rankings.Add(found.Where(a => a.Score >= request.Config.Threshold).ToArray());
                }
                catch (OperationCanceledException) when (timeout.Token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    throw new ServiceException("retrieval_unavailable", "知识检索服务暂不可用", 503);
                }
            }
        }
        if (ragOptions.Value.HybridSearchEnabled)
        {
            var keywordRanking = await RecallByKeywordAsync(visibleKnowledgeIds, request.Question, timeout.Token);
            if (keywordRanking.Count > 0)
            {
                rankings.Add(keywordRanking);
            }
        }

        var rerankKey = ragOptions.Value.RerankEnabled ? request.Config.RerankModelKey?.Trim() : null;
        var candidateLimit = string.IsNullOrEmpty(rerankKey)
            ? topK
            : Math.Clamp(Math.Max(topK, ragOptions.Value.RerankCandidateLimit), 1, 100);
        var best = AiVectorRrf.Fuse(rankings, candidateLimit).ToArray();
        if (best.Length == 0)
        {
            return Empty();
        }
        var rows = await repository.ListReadyCitationRowsAsync(best.Select(a => a.ChunkId).ToArray(), timeout.Token);
        if (rows.Count == 0)
        {
            return Empty();
        }
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        var candidates = best.Where(a => rowMap.ContainsKey(a.ChunkId)).Select(a => (Match: a, Row: rowMap[a.ChunkId]))
            .ToArray();
        if (candidates.Length == 0)
        {
            return Empty();
        }
        var ordered = (string.IsNullOrEmpty(rerankKey)
            ? candidates.Take(topK).Select(a => (a.Row, Score: a.Match.Score))
            : await RerankAsync(rerankKey, request.Question, candidates, topK, timeout.Token, ct)).ToList();

        ordered = await ApplyPostRetrievalAsync(ordered,
            queryVectors.Count == 1 ? queryVectors.Values.First() : null, timeout.Token);
        if (ordered.Count == 0)
        {
            return Empty();
        }

        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        // 父子分块下同一父块的多个子块可能同时命中；父块正文只喂一次，避免上下文重复膨胀。
        var fedParents = new HashSet<(long DocumentId, string ParentContent)>();
        var citationNo = 0;
        foreach (var (row, score) in ordered)
        {
            // 父子分块：命中子块时以父块正文喂上下文（小块召回、大块喂养），引用仍指向子块。
            var feed = string.IsNullOrEmpty(row.ParentContent) ? row.Content : row.ParentContent!;
            if (!string.IsNullOrEmpty(row.ParentContent)
                && !fedParents.Add((row.DocumentId, row.ParentContent)))
            {
                continue;
            }
            var prefix = $"[引用{++citationNo}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
            var remaining = budget - context.Length;
            var feedLength = Math.Min(feed.Length, remaining - prefix.Length - 30);
            if (feedLength <= 0)
            {
                citationNo--;
                break;
            }
            var body = feed[..feedLength];
            var snippet = row.Content.Length <= body.Length ? row.Content : row.Content[..body.Length];
            context.Append(prefix).Append(body).Append('\n');
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, snippet, score));
        }
        if (citations.Count > 0)
        {
            context.Append("</knowledge_context>");
        }
        return citations.Count == 0
            ? Empty()
            : new AiKnowledgeRetrievalResult([new AiChatHistoryMessage("system", context.ToString())], citations);
    }

    /// <summary>关键词通道：数据库全文检索（SQLite FTS5 / PostgreSQL pg_trgm）或 LIKE 粗筛 + 内存打分；失败只影响召回率，不影响向量主链路。</summary>
    private async Task<IReadOnlyList<AiVectorMatch>> RecallByKeywordAsync(IReadOnlyCollection<long> knowledgeIds,
        string question, CancellationToken ct)
    {
        var tokens = AiKnowledgeKeywordSearch.Tokenize(question);
        if (tokens.Count == 0)
        {
            return [];
        }
        try
        {
            var limit = Math.Clamp(ragOptions.Value.HybridSearchCandidateLimit, 1, 100);
            var candidates = await repository.ListKeywordChunksAsync(knowledgeIds, tokens, limit * 2, question, ct);
            return AiKnowledgeKeywordSearch.Rank(candidates, tokens, limit);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogKeywordRecallFailed(logger, ex);
            return [];
        }
    }

    /// <summary>
    /// Rerank 重排：候选按重排分数降序，未返回的候选排在其后并保留融合分数；
    /// 模型缺失、类型不符或调用失败时整体降级为融合原顺序。
    /// </summary>
    private async Task<(AiKnowledgeCitationRow Row, double Score)[]> RerankAsync(string modelKey, string question,
        (AiVectorMatch Match, AiKnowledgeCitationRow Row)[] candidates, int topK,
        CancellationToken timeoutToken, CancellationToken ct)
    {
        try
        {
            var result = await rerankClient.RerankAsync(modelKey, question,
                candidates.Select(a => a.Row.Content).ToArray(), Math.Min(topK, candidates.Length), timeoutToken);
            var scores = result.Items.GroupBy(a => a.Index).ToDictionary(a => a.Key, a => a.Max(b => b.Score));
            if (scores.Count == 0)
            {
                return candidates.Take(topK).Select(a => (a.Row, a.Match.Score)).ToArray();
            }
            return candidates
                .Select((item, index) => (item.Row,
                    Score: scores.TryGetValue(index, out var score) ? score : double.NegativeInfinity))
                .OrderByDescending(a => a.Score)
                .ThenBy(a => a.Row.ChunkId)
                .Take(topK)
                .Select(a => (a.Row, a.Score < 0 ? 0d : a.Score))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogRerankFallback(logger, modelKey, ex);
            return candidates.Take(topK).Select(a => (a.Row, a.Match.Score)).ToArray();
        }
    }

    private static AiKnowledgeRetrievalResult Empty() => new([], []);

    /// <summary>按候选顺序对齐本地已存向量；缺失一律以空向量占位（去重/MMR 内会按相似度 0 处理）。</summary>
    private static ReadOnlyMemory<float>[] BuildVectors(
        IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> ordered,
        IReadOnlyDictionary<long, ReadOnlyMemory<float>> vectors)
        => ordered
            .Select(a => vectors.TryGetValue(a.Row.ChunkId, out var vector)
                ? vector
                : ReadOnlyMemory<float>.Empty)
            .ToArray();

    /// <summary>
    /// 检索后处理链：余弦去重 → token 上下文预算 → Lost-in-the-Middle。
    /// <para>
    /// 顺序遵循评审修订（方案 §4.3）：预算必须早于重排——预算从排名尾部整块丢弃，若先重排，
    /// Lost-in-the-Middle 把弱块放到中段，预算会按位置丢中段块而非最低排名块。
    /// 全程受 <c>Ai:Rag</c> 开关控制，关闭时与现状一致；任一环节异常降级为原顺序（记 Warning），
    /// 不影响检索主链路。去重复用本地已存向量，不重复调用 embedding。
    /// </para>
    /// </summary>
    private async Task<List<(AiKnowledgeCitationRow Row, double Score)>> ApplyPostRetrievalAsync(
        List<(AiKnowledgeCitationRow Row, double Score)> ordered, ReadOnlyMemory<float>? mmrQuery,
        CancellationToken ct)
    {
        if (ordered.Count <= 1)
        {
            return ordered;
        }

        var original = ordered;
        try
        {
            var rag = ragOptions.Value;
            IReadOnlyDictionary<long, ReadOnlyMemory<float>>? vectorMap = null;
            if (rag.EnableRedundancyFilter || rag.EnableMmr)
            {
                vectorMap = await repository.ListChunkVectorsAsync(
                    ordered.Select(a => a.Row.ChunkId).Distinct().ToArray(), ct);
            }

            if (rag.EnableRedundancyFilter)
            {
                var keep = RedundancyFilter.ComputeKeepMask(
                    BuildVectors(ordered, vectorMap!), rag.RedundancyThreshold);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    Log.LogRedundancyDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                if (ordered.Count <= 1)
                {
                    return ordered;
                }
            }

            if (rag.EnableMmr && ordered.Count > 1)
            {
                if (mmrQuery is { } queryVector)
                {
                    var order = MmrSelector.Select(
                        BuildVectors(ordered, vectorMap!), queryVector, ordered.Count, rag.MmrLambda);
                    ordered = order.Select(index => ordered[index]).ToList();
                }
                else
                {
                    // 多 embedding 模型混合：向量空间不一致，MMR 无意义，跳过。
                    Log.LogMmrSkippedMultiModel(logger);
                }
            }

            if (rag.MaxContextTokens > 0)
            {
                var keep = ContextBudget.ComputeKeepMask(
                    ordered.Select(a => a.Row.TokenCount).ToArray(), rag.MaxContextTokens);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    Log.LogContextBudgetDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                if (ordered.Count == 0)
                {
                    return ordered;
                }
            }

            if (rag.EnableLostInMiddle)
            {
                ordered = LostInTheMiddle.Reorder(ordered).ToList();
            }

            return ordered;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogPostRetrievalFallback(logger, ex);
            return original;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "关键词召回失败，已退化为纯向量检索")]
        public static partial void LogKeywordRecallFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 重排失败，已退化为融合原顺序")]
        public static partial void LogRerankFallback(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "检索去重丢弃 {Dropped} 个近重复分段（共 {Total}）")]
        public static partial void LogRedundancyDropped(ILogger logger, int dropped, int total);

        [LoggerMessage(Level = LogLevel.Debug, Message = "上下文 token 预算丢弃 {Dropped} 个低排名分段（共 {Total}）")]
        public static partial void LogContextBudgetDropped(ILogger logger, int dropped, int total);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索后处理失败，已退化为融合原顺序")]
        public static partial void LogPostRetrievalFallback(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "检索命中多个 Embedding 模型，向量空间不一致，已跳过 MMR")]
        public static partial void LogMmrSkippedMultiModel(ILogger logger);
    }
}
