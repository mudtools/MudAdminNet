using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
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
        var items = result.Citations
            .Select(citation => new AiKnowledgePreviewItem(citation.KnowledgeId, citation.KnowledgeName,
                citation.DocumentId, citation.FileName, citation.ChunkId, citation.ChunkNo, citation.Snippet,
                citation.Score))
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
        var ordered = string.IsNullOrEmpty(rerankKey)
            ? candidates.Take(topK).Select(a => (a.Row, Score: a.Match.Score)).ToArray()
            : await RerankAsync(rerankKey, request.Question, candidates, topK, timeout.Token, ct);

        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        var citationNo = 0;
        foreach (var (row, score) in ordered)
        {
            var prefix = $"[引用{++citationNo}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
            var remaining = budget - context.Length;
            var contentLength = Math.Min(row.Content.Length, remaining - prefix.Length - 30);
            if (contentLength <= 0)
            {
                citationNo--;
                break;
            }
            var content = row.Content[..contentLength];
            context.Append(prefix).Append(content).Append('\n');
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, content, score));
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "关键词召回失败，已退化为纯向量检索")]
        public static partial void LogKeywordRecallFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 重排失败，已退化为融合原顺序")]
        public static partial void LogRerankFallback(ILogger logger, string? modelKey, Exception exception);
    }
}
