using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public static class AiVectorRrf
{
    public static IReadOnlyList<AiVectorMatch> Fuse(
        IReadOnlyList<IReadOnlyList<AiVectorMatch>> rankings, int topK)
    {
        const int k = 60;
        // RRF 只认名次：跨通道原始分数不可比（关键词归一化分与向量余弦分不同量纲），
        // 融合后的分数又被归一化覆盖，因此代表匹配按“名次更好”选取，保留该通道的来源标记。
        var fused = new Dictionary<long, (AiVectorMatch Match, double Score, int BestRank)>();
        foreach (var ranking in rankings)
        {
            var rank = 0;
            foreach (var match in ranking.OrderByDescending(a => a.Score).ThenBy(a => a.ChunkId))
            {
                var current = ++rank;
                var score = 1d / (k + current);
                if (fused.TryGetValue(match.ChunkId, out var existing))
                {
                    fused[match.ChunkId] = (current < existing.BestRank ? match : existing.Match,
                        existing.Score + score, Math.Min(current, existing.BestRank));
                }
                else
                {
                    fused[match.ChunkId] = (match, score, current);
                }
            }
        }
        if (fused.Count == 0)
        {
            return [];
        }
        var maximum = fused.Values.Max(a => a.Score);
        return fused.Values.OrderByDescending(a => a.Score).ThenBy(a => a.Match.ChunkId)
            .Take(Math.Clamp(topK, 1, 100))
            .Select(a => a.Match with { Score = a.Score / maximum }).ToArray();
    }
}
