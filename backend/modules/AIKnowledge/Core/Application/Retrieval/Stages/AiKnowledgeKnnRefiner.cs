using System.Globalization;

using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

/// <summary>
/// Knn 两段融合的第二段：按第一段 ID 集合取精确余弦，与词项相似度按库级向量权重融合，
/// <c>sim = tkWeight·tsim + vtWeight·vsim + rankFeatures</c>。
/// <para>
/// <c>vtWeight</c> 取库级 <c>vector_similarity_weight</c>（与 WeightedSum 同一换算，纯向量库为 1），
/// <c>tkWeight = 1 − vtWeight</c>；<c>rankFeatures</c> 一期只接分页质量分且默认权重为 0
/// （见 <see cref="RankFeature"/>），块重要度仍由后续重排阶段统一叠加，避免第二段重复计分。
/// </para>
/// <para>
/// 第一段（文本召回 + 粗排向量融合分）由 <see cref="AiKnowledgeFusionProcessor"/> 产出；
/// 本段只重排，不改变候选集合。
/// </para>
/// </summary>
public sealed class AiKnowledgeKnnRefiner(IAiKnowledgeRetrievalReadStore readStore)
{
    public async Task<CitationCandidate[]> RefineAsync(RetrievalRun run, CitationCandidate[] candidates,
        CancellationToken ct)
    {
        var plan = run.Plan;
        var trace = run.Trace;
        var tokens = AiKnowledgeKeywordSearch.Tokenize(plan.Request.Question);
        var vectors = await readStore.ListChunkVectorsAsync(
            candidates.Select(a => a.Row.ChunkId).Distinct().ToArray(), ct);
        var modelKeyByDocument = plan.Targets
            .GroupBy(a => a.DocumentId)
            .ToDictionary(g => g.Key, g => g.First().Target.EmbeddingModelKey);

        var termSimilarities = new Dictionary<string, double>(candidates.Length);
        var scored = new List<(CitationCandidate Candidate, double Score)>(candidates.Length);
        var fallbackCount = 0;
        var placeholderCount = 0;
        foreach (var candidate in candidates)
        {
            var row = candidate.Row;
            var termScore = AiTermSimilarity.Score(row, tokens);
            var vectorScore = ResolveVectorScore(run, modelKeyByDocument, vectors, row,
                out var usedFallback);
            if (usedFallback)
            {
                fallbackCount++;
            }
            var weight = Math.Clamp(plan.WeightByKnowledge.GetValueOrDefault(row.KnowledgeId), 0d, 1d);
            var score = (1 - weight) * termScore + weight * vectorScore;
            // 第二段重算分数，占位块降权需在此复现，避免被精确余弦覆盖回同权。
            if (AiKnowledgePlaceholderPolicy.IsPlaceholder(row))
            {
                placeholderCount++;
                score *= AiKnowledgePlaceholderPolicy.ScorePenalty;
            }
            termSimilarities[row.ChunkId.ToString(CultureInfo.InvariantCulture)] = termScore;
            scored.Add((candidate, score));
        }

        var refined = scored
            .OrderByDescending(a => a.Score)
            .ThenBy(a => a.Candidate.Row.ChunkId)
            .Select(a => new CitationCandidate(a.Candidate.Row, a.Score))
            .ToArray();
        var notes = new List<string>(2);
        if (fallbackCount > 0)
        {
            notes.Add($"{fallbackCount} 个分段缺少本地向量或查询向量，已回退召回原始分");
        }
        if (placeholderCount > 0)
        {
            notes.Add($"{placeholderCount} 个占位块按 ×{AiKnowledgePlaceholderPolicy.ScorePenalty:0.#} 降权");
        }
        trace.AddStage("knn_fusion", candidates.Length, refined.Length,
            notes.Count == 0 ? null : string.Join("；", notes));
        trace.SetKnnSecondPass(refined.Length, termSimilarities);
        return refined;
    }

    private static double ResolveVectorScore(RetrievalRun run,
        Dictionary<long, string> modelKeyByDocument,
        IReadOnlyDictionary<long, ReadOnlyMemory<float>> vectors, AiKnowledgeCitationRow row,
        out bool usedFallback)
    {
        if (modelKeyByDocument.TryGetValue(row.DocumentId, out var modelKey)
            && run.Embedding.QueryVectors.TryGetValue(modelKey, out var queryVector)
            && vectors.TryGetValue(row.ChunkId, out var chunkVector))
        {
            usedFallback = false;
            // 与加权融合的通道口径保持一致：负余弦截断到 0，保证与 0..1 的 tsim 同量纲。
            return Math.Clamp(RedundancyFilter.CosineSimilarity(chunkVector.Span, queryVector.Span), 0d, 1d);
        }

        usedFallback = true;
        return run.Recall.VectorDebugScores.GetValueOrDefault(row.ChunkId);
    }
}
