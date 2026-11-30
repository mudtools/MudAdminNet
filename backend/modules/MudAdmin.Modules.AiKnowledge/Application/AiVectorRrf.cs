using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application;

public static class AiVectorRrf
{
    public static IReadOnlyList<AiVectorMatch> Fuse(
        IReadOnlyList<IReadOnlyList<AiVectorMatch>> rankings, int topK)
    {
        const int k = 60;
        var fused = new Dictionary<long, (AiVectorMatch Match, double Score)>();
        foreach (var ranking in rankings)
        {
            var rank = 0;
            foreach (var match in ranking.OrderByDescending(a => a.Score).ThenBy(a => a.ChunkId))
            {
                var score = 1d / (k + ++rank);
                if (fused.TryGetValue(match.ChunkId, out var current))
                {
                    if (match.Score > current.Match.Score)
                    {
                        fused[match.ChunkId] = (match, current.Score + score);
                    }
                    else
                    {
                        fused[match.ChunkId] = (current.Match, current.Score + score);
                    }
                }
                else
                {
                    fused[match.ChunkId] = (match, score);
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
