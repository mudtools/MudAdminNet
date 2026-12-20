using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>用途重叠的技能对（判定可计算、可测试；只提示不阻断）。</summary>
public sealed record AiSkillConflict(string LeftName, string RightName, string Reason);

/// <summary>
/// 技能冲突检测唯一口径：<c>intents</c> 交集非空且 <c>tags</c> 的 Jaccard 相似度 ≥ 0.5 视为用途重叠。
/// 供运行期装配诊断与智能体发布体检共用，避免两处各自实现导致判定漂移。
/// </summary>
public static class AiSkillConflictDetector
{
    /// <summary>标签 Jaccard 相似度阈值（含边界）。</summary>
    public const double TagJaccardThreshold = 0.5;

    /// <summary>发布体检问题码。</summary>
    public const string IssueCode = "skill_conflict";

    /// <summary>逐对检测用途重叠；输入为同一批技能的名字与元数据（下标一一对应）。</summary>
    public static IReadOnlyList<AiSkillConflict> FindConflicts(IReadOnlyList<AiSkillMetadata> metadatas,
        IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(metadatas);
        ArgumentNullException.ThrowIfNull(names);
        if (metadatas.Count != names.Count)
        {
            throw new ArgumentException("技能名与元数据数量不一致", nameof(names));
        }

        var conflicts = new List<AiSkillConflict>();
        for (var i = 0; i < metadatas.Count; i++)
        {
            for (var j = i + 1; j < metadatas.Count; j++)
            {
                var reason = DescribeOverlap(metadatas[i], metadatas[j]);
                if (reason is not null)
                {
                    conflicts.Add(new AiSkillConflict(names[i], names[j], reason));
                }
            }
        }
        return conflicts;
    }

    /// <summary>标签 Jaccard 相似度（交并比）；任一侧为空按 0 处理，不做“都空即全等”的推断。</summary>
    public static double TagSimilarity(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        var leftSet = Normalize(left);
        var rightSet = Normalize(right);
        if (leftSet.Count == 0 || rightSet.Count == 0)
        {
            return 0;
        }

        var union = leftSet.Union(rightSet, StringComparer.OrdinalIgnoreCase).Count();
        var intersect = leftSet.Count(item => rightSet.Contains(item));
        return union == 0 ? 0 : (double)intersect / union;
    }

    private static string? DescribeOverlap(AiSkillMetadata left, AiSkillMetadata right)
    {
        var leftIntents = Normalize(left.Intents);
        var sharedIntents = leftIntents.Where(item => Normalize(right.Intents).Contains(item)).ToArray();
        if (sharedIntents.Length == 0)
        {
            return null;
        }

        var similarity = TagSimilarity(left.Tags, right.Tags);
        if (similarity < TagJaccardThreshold)
        {
            return null;
        }

        return $"共同意图：{string.Join("、", sharedIntents)}；标签相似度 {similarity:0.00}";
    }

    private static HashSet<string> Normalize(IReadOnlyList<string> values)
        => new(values.Where(value => !string.IsNullOrWhiteSpace(value)), StringComparer.OrdinalIgnoreCase);
}
