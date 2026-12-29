using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

public sealed partial class AiKnowledgePostRetrievalPipeline(
    IAiKnowledgeRetrievalReadStore readStore,
    IRerankClient rerankClient,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgePostRetrievalPipeline> logger)
{
    public async Task<List<CitationCandidate>> ProcessAsync(RetrievalRun run, CitationCandidate[] candidates,
        Dictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns, CancellationToken ct)
    {
        var plan = run.Plan;
        var request = plan.Request;
        var rag = plan.Rag;
        var trace = run.Trace;
        var timeoutToken = run.TimeoutToken;
        var rankFeatureKnowledgeIds = plan.VisibleKnowledgeIds
            .Where(id => plan.RetrievalSettings.GetValueOrDefault(id)?.RankFeatureEnabled == true)
            .ToArray();
        if (rankFeatureKnowledgeIds.Length > 0)
        {
            try
            {
                var importantFields = new Dictionary<long, IReadOnlyList<AiMetadataField>>();
                foreach (var knowledgeId in rankFeatureKnowledgeIds)
                {
                    var fields = AiKnowledgeMetadataSchema
                        .Parse(plan.RetrievalSettings[knowledgeId].MetadataSchemaJson)
                        .Where(field => field.Important)
                        .ToArray();
                    if (fields.Length > 0)
                    {
                        importantFields[knowledgeId] = fields;
                    }
                }
                IReadOnlyDictionary<long, double> tagScores = importantFields.Count == 0
                    ? new Dictionary<long, double>()
                    : RankFeature.ComputeTagScores(request.Question, importantFields,
                        await readStore.ListDocumentMetadataAsync(rankFeatureKnowledgeIds,
                            candidates.Select(a => a.Row.DocumentId).Distinct().ToArray(), timeoutToken));
                var before = candidates.Length;
                var tsimCount = run.Recall.KeywordTsim?.Count ?? 0;
                candidates = RankFeature.Boost(candidates.Select(a => (a.Row, a.Score)).ToArray(),
                        tagScores, rag.RankFeature, run.Recall.KeywordTsim)
                    .Select(a => new CitationCandidate(a.Row, a.Score))
                    .ToArray();
                trace.AddStage("rank_feature", before, candidates.Length,
                    $"标签相似度、块重要度" + (tsimCount > 0 ? $"与关键词 IDF（{tsimCount} 条）" : string.Empty)
                    + "加权");
            }
            catch (OperationCanceledException) when (timeoutToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogRankFeatureFallback(logger, ex);
                trace.AddStage("rank_feature", candidates.Length, candidates.Length, "rank feature 计算失败，按融合顺序");
            }
        }
        var (_, rerankKey, rerankSkipNote) = RetrievalRerankPolicy.Resolve(rag, request.Config);
        var ordered = (string.IsNullOrEmpty(rerankKey)
            ? candidates.Take(plan.TopK)
            : await RerankAsync(run, rerankKey, candidates, ct,
                new AiUsageContext(request.UserId, AiUsageScenes.Retrieval))).ToList();
        trace.AddStage("rerank", candidates.Length, ordered.Count, rerankSkipNote);
        if (breakdowns is not null)
        {
            foreach (var candidate in ordered)
            {
                breakdowns[candidate.Row.ChunkId] = new AiKnowledgeSimilarityBreakdown(
                    run.Recall.TermDebugScores.GetValueOrDefault(candidate.Row.ChunkId),
                    run.Recall.VectorDebugScores.GetValueOrDefault(candidate.Row.ChunkId),
                    candidate.Score);
            }
        }

        ReadOnlyMemory<float>? mmrQuery = null;
        if (run.Embedding.QueryVectors.Count == 1)
        {
            mmrQuery = run.Embedding.QueryVectors.Values.First();
        }
        ordered = await ApplyPostRetrievalAsync(ordered, mmrQuery, trace, timeoutToken);
        return ordered;
    }

    private async Task<CitationCandidate[]> RerankAsync(RetrievalRun run, string rerankKey,
        CitationCandidate[] candidates, CancellationToken ct, AiUsageContext? usage = null)
    {
        var plan = run.Plan;
        var question = plan.Request.Question;
        var topK = plan.TopK;
        var trace = run.Trace;
        var timeoutToken = run.TimeoutToken;
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var rag = ragOptions.Value;
            var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(
                candidates.Select(a => AiRerankTermWeighting.Build(a.Row)).ToArray(),
                rag.RerankMaxCharsPerDocument,
                rag.RerankMaxTotalChars);
            if (trimmed)
            {
                AiKnowledgeMetrics.RerankInputTrimmedCount.Add(1);
                Log.LogRerankInputTrimmed(logger, candidates.Length, inputs.Count);
                trace.AddStage("rerankInput", candidates.Length, inputs.Count, "单条截断或总量预算收敛");
            }

            if (inputs.Count == 0)
            {
                return candidates.Take(topK).ToArray();
            }

            var result = await rerankClient.RerankAsync(rerankKey, question, inputs.ToArray(),
                Math.Min(topK, inputs.Count), usage, timeoutToken);
            AiKnowledgeMetrics.RerankDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            var scores = new Dictionary<int, double>();
            foreach (var item in result.Items)
            {
                if (item.Index < 0 || item.Index >= indexes.Count)
                {
                    continue;
                }

                var candidateIndex = indexes[item.Index];
                if (!scores.TryGetValue(candidateIndex, out var score) || item.Score > score)
                {
                    scores[candidateIndex] = item.Score;
                }
            }

            if (scores.Count == 0)
            {
                return candidates.Take(topK).ToArray();
            }

            IReadOnlyDictionary<int, double> normalizedScores = AiRerankScoreNormalizer.Normalize(scores);
            return candidates
                .Select((item, index) => (item, index))
                .OrderByDescending(pair => normalizedScores.ContainsKey(pair.index))
                .ThenByDescending(pair => normalizedScores.GetValueOrDefault(pair.index, double.NegativeInfinity))
                .ThenByDescending(pair => pair.item.Score)
                .ThenBy(pair => pair.item.Row.ChunkId)
                .Take(topK)
                .Select(pair => new CitationCandidate(pair.item.Row,
                    normalizedScores.TryGetValue(pair.index, out var score) ? Math.Max(score, 0d) : pair.item.Score))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.RerankFallbackCount.Add(1);
            Log.LogRerankFallback(logger, rerankKey, ex);
            return candidates.Take(topK).ToArray();
        }
    }

    private static ReadOnlyMemory<float>[] BuildVectors(
        IReadOnlyList<CitationCandidate> ordered,
        IReadOnlyDictionary<long, ReadOnlyMemory<float>> vectors)
        => ordered
            .Select(a => vectors.TryGetValue(a.Row.ChunkId, out var vector)
                ? vector
                : ReadOnlyMemory<float>.Empty)
            .ToArray();

    private async Task<List<CitationCandidate>> ApplyPostRetrievalAsync(
        List<CitationCandidate> ordered, ReadOnlyMemory<float>? mmrQuery,
        IRetrievalTraceSink trace, CancellationToken ct)
    {
        if (ordered.Count <= 1)
        {
            trace.AddStage("postRetrieval", ordered.Count, ordered.Count, "候选不足 2 条，跳过后处理");
            return ordered;
        }

        var original = ordered;
        try
        {
            var rag = ragOptions.Value;
            IReadOnlyDictionary<long, ReadOnlyMemory<float>>? vectorMap = null;
            if (rag.EnableRedundancyFilter || rag.EnableMmr)
            {
                vectorMap = await readStore.ListChunkVectorsAsync(
                    ordered.Select(a => a.Row.ChunkId).Distinct().ToArray(), ct);
            }

            if (rag.EnableRedundancyFilter)
            {
                var before = ordered.Count;
                var keep = RedundancyFilter.ComputeKeepMask(
                    BuildVectors(ordered, vectorMap!), rag.RedundancyThreshold);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    AiKnowledgeMetrics.RedundancyDroppedCount.Add(dropped);
                    Log.LogRedundancyDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                trace.AddStage("redundancy", before, ordered.Count);

                if (ordered.Count <= 1)
                {
                    return ordered;
                }
            }

            if (rag.EnableMmr && ordered.Count > 1)
            {
                var before = ordered.Count;
                if (mmrQuery is { } queryVector)
                {
                    var order = MmrSelector.Select(
                        BuildVectors(ordered, vectorMap!), queryVector, ordered.Count, rag.MmrLambda);
                    ordered = order.Select(index => ordered[index]).ToList();
                    trace.AddStage("mmr", before, ordered.Count, "仅重排，不改变候选数");
                }
                else
                {
                    AiKnowledgeMetrics.MmrSkippedCount.Add(1);
                    Log.LogMmrSkippedMultiModel(logger);
                    trace.AddStage("mmr", before, before, "多 Embedding 模型混用，已跳过");
                }
            }

            if (rag.MaxContextTokens > 0)
            {
                var before = ordered.Count;
                var keep = ContextBudget.ComputeKeepMask(
                    ordered.Select(a => a.Row.TokenCount).ToArray(), rag.MaxContextTokens);
                var dropped = keep.Count(static k => !k);
                if (dropped > 0)
                {
                    AiKnowledgeMetrics.BudgetDroppedCount.Add(dropped);
                    Log.LogContextBudgetDropped(logger, dropped, ordered.Count);
                    ordered = ordered.Where((_, index) => keep[index]).ToList();
                }

                trace.AddStage("budget", before, ordered.Count);

                if (ordered.Count == 0)
                {
                    return ordered;
                }
            }

            if (rag.EnableLostInMiddle)
            {
                ordered = LostInTheMiddle.Reorder(ordered).ToList();
                trace.AddStage("lostInMiddle", ordered.Count, ordered.Count, "仅重排，不改变候选数");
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank 模型 {ModelKey} 重排失败，已退化为融合原顺序")]
        public static partial void LogRerankFallback(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "rank feature 计算失败，已按融合顺序继续检索")]
        public static partial void LogRankFeatureFallback(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "重排输入超出模型预算，已从 {Total} 条候选收敛为 {Kept} 条送排")]
        public static partial void LogRerankInputTrimmed(ILogger logger, int total, int kept);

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
