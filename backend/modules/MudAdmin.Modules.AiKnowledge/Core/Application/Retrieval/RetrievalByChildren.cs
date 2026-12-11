using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>父子检索提升后的候选：<see cref="Feed"/> 为喂给模型的正文（父块正文或子块原文）。</summary>
public sealed record PromotedKnowledgeCandidate(
    AiKnowledgeCitationRow Row,
    double Score,
    string Feed,
    int ChildCount);

/// <summary>
/// 父子检索提升（PRD-20 §4.2.3 / §4.4.3）：命中子块后按父块键聚合，喂父块正文、引用仍指向子块。
/// <para>
/// 纯函数（不在检索器内计算）：同一父块下多个子块命中只保留一条候选（取最高分子块作引用），
/// 分数取组内均值；父行缺失或子块无父块键时保留子块原文，保证提升失败不丢候选。
/// </para>
/// </summary>
public static class RetrievalByChildren
{
    public static IReadOnlyList<PromotedKnowledgeCandidate> Promote(
        IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> candidates,
        IReadOnlyDictionary<(long DocumentId, string ParentKey), string> parentContents)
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
                result.Add((new PromotedKnowledgeCandidate(row, score, row.Content, 1), index));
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
            result.Add((new PromotedKnowledgeCandidate(best.Row, sum / group.Count,
                parentContents[groupKey], group.Count), best.Index));
        }

        return result
            .OrderByDescending(a => a.Candidate.Score)
            .ThenBy(a => a.SourceIndex)
            .Select(a => a.Candidate)
            .ToArray();
    }
}
