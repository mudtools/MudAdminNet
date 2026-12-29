using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

public sealed partial class AiKnowledgeRecallService(
    IAiKnowledgeKeywordSearch keywordSearch,
    IAiVectorStoreResolver vectorStoreResolver,
    IOptions<AiRagOptions> ragOptions,
    IAiKeywordScorer keywordScorer,
    AiKeywordQueryNormalizer normalizer,
    ILogger<AiKnowledgeRecallService> logger)
{
    public async Task SearchVectorsAsync(RetrievalPlan plan, QueryEmbeddingResult embeddings, double threshold,
        int limit, List<IReadOnlyList<AiVectorMatch>> sink, IRetrievalTraceSink trace, string channelPrefix,
        CancellationToken timeoutToken)
    {
        foreach (var modelGroup in plan.Targets.GroupBy(a => a.Target.EmbeddingModelKey))
        {
            timeoutToken.ThrowIfCancellationRequested();
            var model = embeddings.Models[modelGroup.Key];
            var embedded = embeddings.EmbeddedByModel[modelGroup.Key];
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
                    var store = await vectorStoreResolver.ResolveAsync(first.Target, timeoutToken);
                    // 索引形态是「为什么不是最优路径」的一半答案：仅预览采集时向适配器查询，生产链路零开销。
                    if (trace is RetrievalTraceCollector collector && store is IVectorIndexInspector inspector)
                    {
                        var indexInfo = await inspector.DescribeAsync(first.Target.Collection,
                            first.Target.Dimension, timeoutToken);
                        collector.SetIndexDiagnostics(store.Provider,
                            string.IsNullOrWhiteSpace(indexInfo.IndexType) ? "n/a" : indexInfo.IndexType,
                            indexInfo.SkippedReason);
                    }
                    var generations = storeGroup.ToDictionary(a => a.DocumentId, a => a.Generation);
                    var channelHits = 0;
                    foreach (var queryVector in embedded)
                    {
                        timeoutToken.ThrowIfCancellationRequested();
                        var found = await store.SearchAsync(first.Target.Collection, queryVector, limit,
                            new AiVectorFilter(storeGroup.Select(a => a.KnowledgeId).Distinct().ToArray(),
                                generations.Keys.ToArray(), generations), timeoutToken);
                        var kept = found.Where(a => a.Score >= threshold).ToArray();
                        AiKnowledgeMetrics.VectorRecallCount.Add(kept.Length);
                        sink.Add(kept);
                        channelHits += kept.Length;
                    }
                    trace.AddChannel(
                        $"{channelPrefix}{RetrievalTraceCollector.VectorChannelPrefix}:{modelGroup.Key}:{first.Target.Collection}",
                        channelHits);
                }
                catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    AiKnowledgeMetrics.RetrievalUnavailableCount.Add(1);
                    Log.LogVectorSearchFailed(logger, modelGroup.Key, first.Target.Collection, ex);
                    throw new ServiceException("retrieval_unavailable", "知识检索服务暂不可用", 503);
                }
            }
        }
    }

    public async Task<AiKeywordRecallResult> RecallByKeywordAsync(IReadOnlyCollection<long> knowledgeIds,
        string question, IRetrievalTraceSink trace, CancellationToken timeoutToken,
        IReadOnlyCollection<long>? documentIds = null, int? limitOverride = null, string channelPrefix = "")
    {
        var tokens = AiKnowledgeKeywordSearch.Tokenize(question, normalizer);
        if (tokens.Count == 0)
        {
            trace.AddChannel(channelPrefix + RetrievalTraceCollector.KeywordChannel, 0, "问题没有可用检索词");
            return Empty();
        }
        try
        {
            var rag = ragOptions.Value;
            var limit = Math.Clamp(limitOverride ?? rag.HybridSearchCandidateLimit, 1,
                rag.MaxRetrievalCandidates);
            var candidates = await keywordSearch.ListKeywordChunksAsync(knowledgeIds, tokens, limit * 2, question,
                documentIds, trace, timeoutToken);
            var ranked = AiKnowledgeKeywordSearch.Rank(candidates, tokens, limit, rag.KeywordChannelWeight);
            var channel = channelPrefix + RetrievalTraceCollector.KeywordChannel;
            trace.AddChannel(channel, ranked.Count);
            if (ranked.Count > 0)
            {
                trace.AddChannel(channel + ":content",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceContent));
                trace.AddChannel(channel + ":keyword",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceKeyword));
                trace.AddChannel(channel + ":question",
                    ranked.Count(a => a.Source == AiKnowledgeKeywordSearch.SourceQuestion));
            }

            var (tsimById, idfById) = await ScoreIdfAsync(ranked, candidates, tokens, knowledgeIds,
                documentIds, rag, trace, timeoutToken);
            return new AiKeywordRecallResult(ranked, tsimById, idfById);
        }
        catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.KeywordFallbackCount.Add(1);
            Log.LogKeywordRecallFailed(logger, ex);
            trace.AddChannel(channelPrefix + RetrievalTraceCollector.KeywordChannel, 0,
                "关键词召回失败，已退化为纯向量检索");
            return Empty();
        }
    }

    private static AiKeywordRecallResult Empty() =>
        new([], new Dictionary<long, double>(), new Dictionary<long, IReadOnlyList<AiKeywordTermScore>>());

    /// <summary>
    /// 计算关键词通道 IDF/tsim。统计或打分失败只降级为「无 tsim」，不影响关键词召回本身。
    /// </summary>
    private async Task<(IReadOnlyDictionary<long, double> Tsim, IReadOnlyDictionary<long, IReadOnlyList<AiKeywordTermScore>> Idf)>
        ScoreIdfAsync(IReadOnlyList<AiVectorMatch> ranked, IReadOnlyList<AiKnowledgeKeywordChunk> candidates,
            IReadOnlyList<string> tokens, IReadOnlyCollection<long> knowledgeIds,
            IReadOnlyCollection<long>? documentIds, AiRagOptions rag,
            IRetrievalTraceSink trace, CancellationToken timeoutToken)
    {
        var emptyTsim = new Dictionary<long, double>();
        var emptyIdf = new Dictionary<long, IReadOnlyList<AiKeywordTermScore>>();
        if (!rag.KeywordScoring.Enabled || ranked.Count == 0)
        {
            return (emptyTsim, emptyIdf);
        }
        try
        {
            timeoutToken.ThrowIfCancellationRequested();
            var statistics = await keywordSearch.GetTermStatisticsAsync(knowledgeIds, tokens, documentIds,
                timeoutToken);
            var candidateById = candidates.ToDictionary(static item => item.ChunkId);
            var tsim = new Dictionary<long, double>(ranked.Count);
            var details = new Dictionary<long, IReadOnlyList<AiKeywordTermScore>>(ranked.Count);
            foreach (var match in ranked)
            {
                if (!candidateById.TryGetValue(match.ChunkId, out var candidate))
                {
                    continue;
                }
                var score = keywordScorer.Score(candidate, tokens, statistics);
                tsim[match.ChunkId] = score.Value;
                details[match.ChunkId] = score.Terms;
            }

            trace.AddStage("keyword_idf", ranked.Count, tsim.Count,
                $"N={statistics.TotalChunks}，词项数={tokens.Count}");
            return (tsim, details);
        }
        catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogKeywordIdfFallback(logger, ex);
            trace.AddStage("keyword_idf", ranked.Count, 0, "IDF 统计失败，本次不参与提权");
            return (emptyTsim, emptyIdf);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "向量检索失败，已按服务不可用处理：模型 {ModelKey}，集合 {Collection}")]
        public static partial void LogVectorSearchFailed(ILogger logger, string? modelKey, string collection,
            Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "关键词召回失败，已退化为纯向量检索")]
        public static partial void LogKeywordRecallFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "关键词 IDF 统计失败，本次不参与提权")]
        public static partial void LogKeywordIdfFallback(ILogger logger, Exception exception);
    }
}
