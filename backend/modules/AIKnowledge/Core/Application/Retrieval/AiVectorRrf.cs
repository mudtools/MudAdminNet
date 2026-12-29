using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public static class AiVectorRrf
{
    public static IReadOnlyList<AiVectorMatch> Fuse(
        IReadOnlyList<IReadOnlyList<AiVectorMatch>> rankings, int topK)
    {
        const int k = 60;
        // RRF 只认名次：跨通道原始分数不可比（关键词归一化分与向量余弦分不同量纲），
        // 融合后的分数又被归一化覆盖，因此代表匹配按“名次更好”选取；
        // 去重会丢掉未入选通道的 Source，故用 KeywordHit 合并保留「关键词也命中」这一事实。
        var fused = new Dictionary<long, (AiVectorMatch Match, double Score, int BestRank, bool KeywordHit)>();
        foreach (var ranking in rankings)
        {
            var rank = 0;
            foreach (var match in ranking.OrderByDescending(a => a.Score).ThenBy(a => a.ChunkId))
            {
                var current = ++rank;
                var score = 1d / (k + current);
                var keywordHit = match.KeywordHit || !string.IsNullOrWhiteSpace(match.Source);
                if (fused.TryGetValue(match.ChunkId, out var existing))
                {
                    fused[match.ChunkId] = (current < existing.BestRank ? match : existing.Match,
                        existing.Score + score, Math.Min(current, existing.BestRank),
                        existing.KeywordHit || keywordHit);
                }
                else
                {
                    fused[match.ChunkId] = (match, score, current, keywordHit);
                }
            }
        }
        if (fused.Count == 0)
        {
            return [];
        }
        var maximum = fused.Values.Max(a => a.Score);
        // 候选上限由调用方按 Rag:MaxRetrievalCandidates 收敛，此处只保证非负，不再写死更小的常数。
        return fused.Values.OrderByDescending(a => a.Score).ThenBy(a => a.Match.ChunkId)
            .Take(Math.Max(1, topK))
            .Select(a => a.Match with
            {
                Score = a.Score / maximum,
                KeywordHit = a.KeywordHit || a.Match.KeywordHit
            }).ToArray();
    }
}
