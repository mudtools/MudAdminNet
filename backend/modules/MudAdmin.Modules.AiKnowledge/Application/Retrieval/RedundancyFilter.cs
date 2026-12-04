using System.Numerics;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 余弦去重（RedundancyFilter）：贪心保留每个候选，仅当它与所有已保留候选的余弦相似度
/// 均低于阈值时才保留；否则丢弃并记日志。
/// <para>
/// </summary>
public static class RedundancyFilter
{
    /// <summary>
    /// 计算保留掩码。<paramref name="vectors"/> 与候选一一对应；向量缺失（空）的候选直接保留，
    /// 不参与相似度比较（无法判定重复时不误删）。
    /// </summary>
    public static bool[] ComputeKeepMask(IReadOnlyList<ReadOnlyMemory<float>> vectors, double threshold)
    {
        var count = vectors.Count;
        var keep = new bool[count];
        var accepted = new List<ReadOnlyMemory<float>>(count);

        for (var i = 0; i < count; i++)
        {
            var vector = vectors[i];
            if (vector.Length == 0)
            {
                keep[i] = true;
                continue;
            }

            var redundant = false;
            foreach (var kept in accepted)
            {
                if (CosineSimilarity(vector.Span, kept.Span) >= threshold)
                {
                    redundant = true;
                    break;
                }
            }

            if (redundant)
            {
                continue;
            }

            keep[i] = true;
            accepted.Add(vector);
        }

        return keep;
    }

    /// <summary>向量余弦相似度；长度不等或任一零向量返回 0。</summary>
    internal static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0d;
        }

        double dot = 0d;
        double normA = 0d;
        double normB = 0d;
        var i = 0;
        if (Vector.IsHardwareAccelerated && a.Length >= Vector<float>.Count)
        {
            var dotV = Vector<float>.Zero;
            var normAV = Vector<float>.Zero;
            var normBV = Vector<float>.Zero;
            var last = a.Length - Vector<float>.Count;
            for (; i <= last; i += Vector<float>.Count)
            {
                var va = new Vector<float>(a[i..]);
                var vb = new Vector<float>(b[i..]);
                dotV += va * vb;
                normAV += va * va;
                normBV += vb * vb;
            }

            dot = Vector.Sum(dotV);
            normA = Vector.Sum(normAV);
            normB = Vector.Sum(normBV);
        }

        for (; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denominator = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denominator == 0d ? 0d : dot / denominator;
    }
}
