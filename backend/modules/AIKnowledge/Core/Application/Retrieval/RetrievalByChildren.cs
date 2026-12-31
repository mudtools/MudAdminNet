using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>父子检索提升后的候选：<see cref="Feed"/> 为喂给模型的正文（父块正文或子块原文），
/// <see cref="FeedTokenCount"/> 为与 <see cref="Feed"/> 等价的 token 计量，预算只认这个值。</summary>
public sealed record PromotedKnowledgeCandidate(
    AiKnowledgeCitationRow Row,
    double Score,
    string Feed,
    int ChildCount,
    int FeedTokenCount);

/// <summary>
/// 父子检索提升：命中子块后按父块键聚合，喂父块正文、引用仍指向子块。
/// <para>
/// 纯函数（不在检索器内计算）：同一父块下多个子块命中只保留一条候选（取最高分子块作引用），
/// 分数取组内均值；父行缺失或子块无父块键时保留子块原文，保证提升失败不丢候选。
/// </para>
/// </summary>
public static class RetrievalByChildren
{
    public static IReadOnlyList<PromotedKnowledgeCandidate> Promote(
        IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> candidates,
        IReadOnlyDictionary<(long DocumentId, string ParentKey), ParentChunkContext> parentContents)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var result = new List<(PromotedKnowledgeCandidate Candidate, int SourceIndex)>(candidates.Count);
        var groups = new Dictionary<(long DocumentId, string ParentKey), List<(AiKnowledgeCitationRow Row, double Score,
            int Index)>>();
        for (var index = 0; index < candidates.Count; index++)
        {
            var (row, score) = candidates[index];
            var parentKey = row.ParentKey;
            if (string.IsNullOrEmpty(parentKey) || !parentContents.ContainsKey((row.DocumentId, parentKey)))
            {
                // 无父块键（短文档整篇成块）或父行缺失：按子块原文喂，不做提升。
                result.Add((new PromotedKnowledgeCandidate(row, score, row.Content, 1, row.TokenCount), index));
                continue;
            }

            var groupKey = (row.DocumentId, parentKey);
            if (!groups.TryGetValue(groupKey, out var group))
            {
                groups[groupKey] = group = [];
            }
            group.Add((row, score, index));
        }

        foreach (var (groupKey, group) in groups)
        {
            var best = group[0];
            var sum = 0d;
            foreach (var item in group)
            {
                sum += item.Score;
                if (item.Score > best.Score)
                {
                    best = item;
                }
            }

            var parent = parentContents[groupKey];
            // 父块 token 数以落库值为准；脏数据（<=0）时用字符数保守上界折算，绝不因计量为 0 绕过预算。
            var feedTokens = parent.TokenCount > 0 ? parent.TokenCount : EstimateTokens(parent.Content);
            result.Add((new PromotedKnowledgeCandidate(best.Row, sum / group.Count, parent.Content, group.Count,
                feedTokens), best.Index));
        }

        return result
            .OrderByDescending(a => a.Candidate.Score)
            .ThenBy(a => a.SourceIndex)
            .Select(a => a.Candidate)
            .ToArray();
    }

    /// <summary>父块 token 数缺失时的保守上界（每 2 字符至少 1 token），仅用于异常脏数据的兜底计量。</summary>
    private static int EstimateTokens(string text)
        => string.IsNullOrEmpty(text) ? 1 : Math.Max(1, (text.Length + 1) / 2);
}
