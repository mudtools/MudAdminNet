using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

public sealed record GraphEntityMergeCandidate(int LeftIndex, int RightIndex, double Score);

/// <summary>
/// 图谱实体合并候选粗筛：字符一元 + bigram 混合 Dice 与子串包含相似度（名称与别名取最高分），
/// 适配中文 2~4 字短实体名，排除已按归一化名与同类型精确相同的对。
/// </summary>
public static class GraphEntityMergeCandidateScorer
{
    public const int MaxCandidatePairs = 500;

    public static double ComputeNameSimilarity(string? left, string? right)
    {
        var a = CompactName(left);
        var b = CompactName(right);
        if (a.Length == 0 || b.Length == 0)
        {
            return 0d;
        }
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 1d;
        }

        var unigram = Dice(SetOf(a.Select(ch => ch.ToString())), SetOf(b.Select(ch => ch.ToString())));
        var bigramsA = Bigrams(a);
        var bigramsB = Bigrams(b);
        var bigram = bigramsA.Count == 0 || bigramsB.Count == 0
            ? unigram
            : Dice(bigramsA, bigramsB);
        var hybrid = 0.5d * unigram + 0.5d * bigram;

        var shorter = a.Length <= b.Length ? a : b;
        var longer = a.Length <= b.Length ? b : a;
        var containment = shorter.Length >= 2 && longer.Contains(shorter, StringComparison.Ordinal)
            ? 2d * shorter.Length / (a.Length + b.Length)
            : 0d;
        return Math.Clamp(Math.Max(hybrid, containment), 0d, 1d);
    }

    public static double ScorePair(AiKnowledgeExtractedEntity left, AiKnowledgeExtractedEntity right)
    {
        var best = 0d;
        foreach (var leftName in NamesOf(left))
        {
            foreach (var rightName in NamesOf(right))
            {
                best = Math.Max(best, ComputeNameSimilarity(leftName, rightName));
            }
        }
        return best;
    }

    /// <summary>先按 (归一化名, 归一化类型) 收敛实体，再产出分数 ≥ 阈值的候选对（按分数降序稳定排序）。</summary>
    public static IReadOnlyList<GraphEntityMergeCandidate> FindCandidates(
        IReadOnlyList<AiKnowledgeExtractedEntity> entities, double threshold)
    {
        var canonical = Canonicalize(entities);
        var found = new List<GraphEntityMergeCandidate>();
        for (var i = 0; i < canonical.Count; i++)
        {
            for (var j = i + 1; j < canonical.Count; j++)
            {
                if (string.Equals(canonical[i].NormalizedName, canonical[j].NormalizedName, StringComparison.Ordinal)
                    && string.Equals(canonical[i].Type, canonical[j].Type, StringComparison.Ordinal))
                {
                    continue;
                }

                var score = ScorePair(canonical[i].Entity, canonical[j].Entity);
                if (score + 1e-9 >= threshold)
                {
                    found.Add(new GraphEntityMergeCandidate(i, j, score));
                }
            }
        }

        return found
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.LeftIndex)
            .ThenBy(candidate => candidate.RightIndex)
            .Take(MaxCandidatePairs)
            .ToList();
    }

    internal static List<(string NormalizedName, string Type, AiKnowledgeExtractedEntity Entity)> Canonicalize(
        IReadOnlyList<AiKnowledgeExtractedEntity> entities)
    {
        var list = new List<(string, string, AiKnowledgeExtractedEntity)>();
        var seen = new HashSet<(string, string)>();
        foreach (var entity in entities)
        {
            var norm = AiKnowledgeGraphNormalizer.NormalizeName(entity.Name);
            if (norm.Length == 0)
            {
                continue;
            }
            var type = AiKnowledgeGraphNormalizer.NormalizeType(entity.Type);
            if (seen.Add((norm, type)))
            {
                list.Add((norm, type, entity));
            }
        }
        return list;
    }

    private static string CompactName(string? value)
        => AiKnowledgeGraphNormalizer.NormalizeName(value).Replace(" ", string.Empty, StringComparison.Ordinal);

    private static IEnumerable<string> NamesOf(AiKnowledgeExtractedEntity entity)
        => new[] { entity.Name }.Concat(entity.Aliases).Where(name => !string.IsNullOrWhiteSpace(name));

    private static HashSet<string> SetOf(IEnumerable<string> items) => new(items, StringComparer.Ordinal);

    private static HashSet<string> Bigrams(string compact)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < compact.Length; i++)
        {
            set.Add(compact.Substring(i, 2));
        }
        return set;
    }

    private static double Dice(HashSet<string> left, HashSet<string> right)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return 0d;
        }
        var intersection = left.Count(item => right.Contains(item));
        return 2d * intersection / (left.Count + right.Count);
    }
}
