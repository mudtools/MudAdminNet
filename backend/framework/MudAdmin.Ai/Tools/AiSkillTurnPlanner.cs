using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Tools;

/// <summary>被轮级预算裁掉的技能及原因（数量 / 字符），供轮次诊断日志留痕。</summary>
public sealed record AiSkillTrimmed(string Name, int Version, string Reason);

/// <summary>
/// 轮级装配计划（纯函数，可测）：
/// 装配顺序确定性为「显式 SkillRefs 优先（保持引用顺序）→ priority 降序 → version_no 降序 → 名称升序」，
/// 再按「数量上限」「字符总预算」两刀裁剪；首个技能恒定装载，避免单条超长把整轮技能清空。
/// </summary>
public static class AiSkillTurnPlanner
{
    /// <summary>裁剪原因：超出单轮装载数量上限。</summary>
    public const string TrimReasonCount = "数量";

    /// <summary>裁剪原因：超出单轮注入字符总预算。</summary>
    public const string TrimReasonChars = "字符";

    /// <summary>按确定性顺序排列本轮技能（显式引用在前，其余按优先级与版本号倒序）。</summary>
    public static IReadOnlyList<AiPublishedSkill> Order(IEnumerable<AiPublishedSkill> packages,
        IReadOnlyList<long> explicitVersionIds)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(explicitVersionIds);

        var list = packages.ToList();
        if (explicitVersionIds.Count == 0)
        {
            return SortByPriority(list);
        }

        var explicitOrder = new Dictionary<long, int>(explicitVersionIds.Count);
        for (var i = 0; i < explicitVersionIds.Count; i++)
        {
            explicitOrder.TryAdd(explicitVersionIds[i], i);
        }

        var ordered = list.Where(package => explicitOrder.ContainsKey(package.Id))
            .OrderBy(package => explicitOrder[package.Id])
            .ToList();
        ordered.AddRange(SortByPriority(list.Where(package => !explicitOrder.ContainsKey(package.Id))));
        return ordered;
    }

    /// <summary>
    /// 按轮级预算裁剪：<paramref name="contentLengths"/> 与 <paramref name="ordered"/> 下标一一对应。
    /// 返回装载下标与裁剪清单（均保持装配顺序）。
    /// </summary>
    public static (IReadOnlyList<int> LoadedIndexes, IReadOnlyList<AiSkillTrimmed> Trimmed) Plan(
        IReadOnlyList<AiPublishedSkill> ordered, IReadOnlyList<int> contentLengths, int maxSkills,
        int maxTotalChars)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(contentLengths);
        if (contentLengths.Count != ordered.Count)
        {
            throw new ArgumentException("内容长度与技能数量不一致", nameof(contentLengths));
        }

        var countLimit = Math.Max(0, maxSkills);
        var charLimit = Math.Max(1, maxTotalChars);
        var loaded = new List<int>();
        var trimmed = new List<AiSkillTrimmed>();
        var totalChars = 0;

        for (var i = 0; i < ordered.Count; i++)
        {
            var package = ordered[i];
            if (loaded.Count >= countLimit)
            {
                trimmed.Add(new AiSkillTrimmed(package.Name, package.Version, TrimReasonCount));
                continue;
            }

            // 首个技能恒定装载：单条超预算时仍保留，避免整轮没有任何技能上下文
            if (loaded.Count > 0 && totalChars + contentLengths[i] > charLimit)
            {
                trimmed.Add(new AiSkillTrimmed(package.Name, package.Version, TrimReasonChars));
                continue;
            }

            loaded.Add(i);
            totalChars += contentLengths[i];
        }

        return (loaded, trimmed);
    }

    private static List<AiPublishedSkill> SortByPriority(IEnumerable<AiPublishedSkill> packages)
        => packages
            .OrderByDescending(package => package.Metadata?.Priority ?? 0)
            .ThenByDescending(package => package.Version)
            .ThenBy(package => package.Name, StringComparer.Ordinal)
            .ToList();
}
