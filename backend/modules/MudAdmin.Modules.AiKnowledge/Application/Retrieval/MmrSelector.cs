using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// MMR（最大边际相关）多样性选择：贪心地选出既与查询相关、又与已选结果尽可能不相似的候选。
/// <para>
/// 移植自 RAG.NET <c>MmrSelector</c>，但**复用已存向量**（候选向量由调用方从 chunk.vector 读取，
/// 查询向量由检索时已算好的 embedding 传入），不再重新 embedding。返回选中候选的原始下标（按选择顺序）。
/// 打分公式：<c>score = λ·sim(candidate, query) − (1−λ)·max sim(candidate, selected)</c>。
/// 需在**单一向量空间**内使用（同一 embedding 模型）；多模型混合不适用，由调用方跳过。
/// </para>
/// </summary>
public static class MmrSelector
{
    /// <summary>
    /// 从 <paramref name="candidateVectors"/> 中选出最多 <paramref name="topK"/> 个下标。
    /// 缺失向量（空）按相似度 0 处理，不报错。
    /// </summary>
    public static int[] Select(IReadOnlyList<ReadOnlyMemory<float>> candidateVectors,
        ReadOnlyMemory<float> queryVector, int topK, double lambda)
    {
        var count = candidateVectors.Count;
        if (count == 0)
        {
            return [];
        }
        if (lambda is < 0d or > 1d)
        {
            throw new DomainException("MMR lambda 必须在 0~1 之间");
        }

        var k = Math.Clamp(topK, 1, count);
        var selected = new List<int>(k);
        var taken = new bool[count];

        // 预计算每个候选与查询的相似度，避免重复计算。
        var querySim = new double[count];
        for (var i = 0; i < count; i++)
        {
            querySim[i] = candidateVectors[i].IsEmpty
                ? 0d
                : RedundancyFilter.CosineSimilarity(candidateVectors[i].Span, queryVector.Span);
        }

        for (var iter = 0; iter < k; iter++)
        {
            var bestIndex = -1;
            var bestScore = double.NegativeInfinity;
            for (var i = 0; i < count; i++)
            {
                if (taken[i])
                {
                    continue;
                }

                var maxSimSelected = 0d;
                foreach (var chosen in selected)
                {
                    if (candidateVectors[i].IsEmpty || candidateVectors[chosen].IsEmpty)
                    {
                        continue;
                    }
                    var similarity = RedundancyFilter.CosineSimilarity(
                        candidateVectors[i].Span, candidateVectors[chosen].Span);
                    if (similarity > maxSimSelected)
                    {
                        maxSimSelected = similarity;
                    }
                }

                var score = lambda * querySim[i] - (1d - lambda) * maxSimSelected;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
            {
                break;
            }
            selected.Add(bestIndex);
            taken[bestIndex] = true;
        }

        return selected.ToArray();
    }
}
