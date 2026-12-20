using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 技能工具的技能集解析唯一口径：授权页/全量列举、发布快照显式引用、未声明时回落配置的技能版本 ID。
/// 技能注入工具与资源读取工具共用，避免两处对「本轮允许哪些技能」各自解释导致越权或漏挂。
/// </summary>
internal static class AiSkillSelection
{
    /// <summary>解析本轮允许的技能版本 ID（去重、去非正数；空集合表示不挂载技能）。</summary>
    public static async Task<IReadOnlyList<long>> ResolveEnabledIdsAsync(IAiSkillCatalog catalog,
        AiToolSourceContext context, CancellationToken ct)
    {
        var ids = context.IncludeAllSkills
            ? (await catalog.ListEnabledAsync(ct)).Select(package => package.Id).ToArray()
            : context.SkillRefs is { Count: > 0 }
                ? context.SkillRefs.ToArray()
                : context.Skills?.SkillVersionIds?.ToArray();

        return ids is { Length: > 0 }
            ? ids.Where(id => id > 0).Distinct().ToArray()
            : [];
    }
}
