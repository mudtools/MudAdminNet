namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// rerank 原始分归一化（PRD-25 §4.5）：把 reranker 返回的原始分按 min-max 映射到 [0,1]，
/// 与融合分（加权求和 / RRF 名次分）保持同一量纲，保证「换 rerank 模型不改变排序口径」——
/// 不同 rerank 服务的分数可能是 0..1、0..100 或对数几率，直接比较会让排序随模型漂移。
/// <para>
/// 退化兜底：全部同分（含单条候选）时 min-max 无定义，此时保持原分——强行置 0/1 会把
/// 「无区分度」伪造成「最好/最差」，比不缩放更糟；未送排/未返回的候选本来就不在入参内。
/// </para>
/// <para>纯函数：不在检索器内联计算，便于直接单测公式与边界（对齐 <see cref="AiVectorWeightedFusion"/>）。</para>
/// </summary>
public static class AiRerankScoreNormalizer
{
    /// <summary>对一批候选的 rerank 原始分做 min-max 归一化；空集、单条、全同分原样返回。</summary>
    public static double[] Normalize(IReadOnlyList<double> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        if (scores.Count <= 1)
        {
            return [.. scores];
        }

        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var score in scores)
        {
            if (!double.IsFinite(score))
            {
                continue;
            }
            if (score < min)
            {
                min = score;
            }
            if (score > max)
            {
                max = score;
            }
        }

        // 无非有限值或极差为 0：归一化无意义，保持原分。
        if (double.IsPositiveInfinity(min) || !(max > min))
        {
            return [.. scores];
        }

        var span = max - min;
        return scores
            .Select(score => double.IsFinite(score) ? (score - min) / span : score)
            .ToArray();
    }

    /// <summary>对「候选下标 → rerank 原始分」做归一化；键序保持不变，未出现在入参中的候选不受影响。</summary>
    public static IReadOnlyDictionary<int, double> Normalize(IReadOnlyDictionary<int, double> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        var normalized = Normalize(scores.Values.ToArray());
        var result = new Dictionary<int, double>(scores.Count);
        var index = 0;
        foreach (var key in scores.Keys)
        {
            result[key] = normalized[index++];
        }
        return result;
    }
}
