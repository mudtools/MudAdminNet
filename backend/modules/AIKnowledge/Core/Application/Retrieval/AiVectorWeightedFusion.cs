using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 加权融合：<c>sim = (1-vw)·tsim + vw·vsim</c>。
/// <para>
/// 可比性前提：<c>tsim</c> 直接复用 <see cref="AiKnowledgeKeywordSearch.Rank"/> 已归一化到 0..1 的分数，
/// <c>vsim</c> 为余弦相似度截断到 0..1；两侧同量纲后才允许加权相加——这一前提显式推翻了
/// <see cref="AiVectorRrf"/> 注释里"跨通道原始分数不可比"的旧结论，若未来任一通道改口径需同步复核。
/// </para>
/// <para>纯函数：不在检索器内计算，便于直接单测公式与权重边界。</para>
/// </summary>
public static class AiVectorWeightedFusion
{
    public static IReadOnlyList<AiVectorMatch> Fuse(
        IReadOnlyList<AiVectorMatch> keywordMatches,
        IReadOnlyList<IReadOnlyList<AiVectorMatch>> vectorRankings,
        IReadOnlyDictionary<long, double> vectorWeights,
        int topK)
    {
        // 同一分段可能在关键词降级重试/多个向量库中重复出现：取各通道最高分，避免重复累加。
        var keywordScores = new Dictionary<long, (AiVectorMatch Match, double Score)>();
        foreach (var match in keywordMatches)
        {
            var score = Math.Clamp(match.Score, 0d, 1d);
            if (!keywordScores.TryGetValue(match.ChunkId, out var existing) || score > existing.Score)
            {
                keywordScores[match.ChunkId] = (match, score);
            }
        }

        var vectorScores = new Dictionary<long, (AiVectorMatch Match, double Score)>();
        foreach (var match in vectorRankings.SelectMany(ranking => ranking))
        {
            var score = Math.Clamp(match.Score, 0d, 1d);
            if (!vectorScores.TryGetValue(match.ChunkId, out var existing) || score > existing.Score)
            {
                vectorScores[match.ChunkId] = (match, score);
            }
        }

        var fused = new List<(AiVectorMatch Match, double Score)>();
        foreach (var chunkId in keywordScores.Keys.Union(vectorScores.Keys))
        {
            var hasKeyword = keywordScores.TryGetValue(chunkId, out var keyword);
            var hasVector = vectorScores.TryGetValue(chunkId, out var vector);
            var match = hasVector ? vector.Match : keyword.Match;
            // 双通道命中时融合只保留一个代表匹配：向量分是最终排序依据，但「关键词也命中」必须随融合结果带走，
            // 否则 filter_empty 会把同时命中关键词的占位块误判为纯向量命中而丢弃。
            if (hasKeyword)
            {
                match = match with { KeywordHit = true };
            }
            var weight = Math.Clamp(
                vectorWeights.TryGetValue(match.KnowledgeId, out var configured) ? configured : 0d, 0d, 1d);
            var score = (1 - weight) * (hasKeyword ? keyword.Score : 0d)
                        + weight * (hasVector ? vector.Score : 0d);
            fused.Add((match, score));
        }

        // 上限由调用方按系统候选规模给出（精排上限可配到 MaxRetrievalCandidates），此处不再二次硬钳。
        return fused.OrderByDescending(a => a.Score).ThenBy(a => a.Match.ChunkId)
            .Take(Math.Max(1, topK))
            .Select(a => a.Match with { Score = a.Score })
            .ToArray();
    }
}
