using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Application.System;

/// <summary>技能版本活动引用（草稿 + 已发布）保护与计数。</summary>
public sealed class AiSkillReferenceGuard(IAiAgentSkillStore skillStore)
{
    public async Task GuardActiveReferencesAsync(IReadOnlyCollection<long> skillVersionIds, string action,
        CancellationToken ct)
    {
        if (skillVersionIds.Count == 0)
        {
            return;
        }
        var references = await skillStore.ListActiveReferencesBySkillVersionIdsAsync(skillVersionIds, ct);
        if (references.Count == 0)
        {
            return;
        }
        var preview = string.Join("、", references
            .Select(reference => $"{reference.AgentName} v{reference.VersionNo}")
            .Distinct(StringComparer.Ordinal)
            .Take(3));
        if (references.Count > 3)
        {
            preview += " 等";
        }
        throw new ServiceException(
            $"技能已被 {references.Count} 个智能体版本引用（{preview}），不能{action}；请先在对应智能体的编排配置中移除");
    }

    public Task<int> CountActiveReferencesAsync(long skillVersionId, CancellationToken ct)
        => skillStore.CountActiveReferencesAsync(skillVersionId, ct);
}
