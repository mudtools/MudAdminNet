using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>
/// 技能引用校验：绑定版本或所属技能不存在 / 已删除 / 已停用直接阻断；
/// 绑定版本落后最新版本时给出非阻断 Warning（可在智能体编排中升级）。
/// </summary>
internal sealed class SkillPublishRule(
    IEnumerable<ISysAiSkillRepository> skillRepositories,
    IEnumerable<ISysAiSkillVersionRepository> skillVersionRepositories,
    IEnumerable<IAiToolGrantProvider> toolGrantProviders) : IAiAgentPublishRule
{
    private readonly ISysAiSkillRepository? _skillRepository =
        AiAgentPublishOptionalPorts.SingleOrNone(skillRepositories, "技能仓储");

    private readonly ISysAiSkillVersionRepository? _skillVersionRepository =
        AiAgentPublishOptionalPorts.SingleOrNone(skillVersionRepositories, "技能版本仓储");

    private readonly IAiToolGrantProvider? _toolGrantProvider =
        AiAgentPublishOptionalPorts.SingleOrNone(toolGrantProviders, "工具有效授权");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        if (context.SkillBindings.Count == 0)
        {
            return AiAgentPublishRuleResult.Empty;
        }
        if (!context.HasSkillStore)
        {
            issues.Add(AiAgentPublishIssues.Blocking("skill_store_missing",
                "技能关系存储未装配，无法发布绑定了技能的智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var skillRepository = _skillRepository;
        var skillVersionRepository = _skillVersionRepository;
        if (skillRepository is null || skillVersionRepository is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("skill_module_missing",
                "技能模块未启用，无法发布绑定了技能的智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        // 全量已授权 ToolKey 集合：复用工具授权端口（ListAsync），避免新增独立查询路径；未装配则跳过该 Warning。
        var grantedToolKeys = _toolGrantProvider is null
            ? null
            : (await _toolGrantProvider.ListAsync(ct))
                .Select(entry => entry.ToolKey)
                .ToHashSet(StringComparer.Ordinal);

        foreach (var binding in context.SkillBindings)
        {
            var version = await skillVersionRepository.GetAsync(binding.SkillVersionId, ct);
            if (version is null)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能版本不存在或已删除：#{binding.SkillVersionId}"));
                continue;
            }
            var skill = await skillRepository.GetAsync(version.SkillId, ct);
            if (skill is null)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能不存在或已删除：#{version.SkillId}"));
                continue;
            }
            if (!skill.IsEnabled)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能已停用：#{skill.Id} {skill.Name}"));
                continue;
            }
            var latest = await skillVersionRepository.GetLatestAsync(skill.Id, ct);
            if (latest is not null && version.VersionNo < latest.VersionNo)
            {
                issues.Add(AiAgentPublishIssues.Warning("skill_version_outdated",
                    $"技能「{skill.Name}」绑定 v{version.VersionNo}，当前最新 v{latest.VersionNo}，可在编排中升级"));
            }
            // 绑定技能若未授权给任何角色，非超管运行期将看不到该技能工具（超管旁路），给出不阻断的 Warning
            if (grantedToolKeys is not null && !grantedToolKeys.Contains(AiToolKeys.Skill(skill.Name)))
            {
                issues.Add(AiAgentPublishIssues.Warning("skill_not_granted",
                    $"技能「{skill.Name}」未授权给任何角色，普通用户运行期将看不到该技能工具（超级管理员不受影响）"));
            }
        }
        return AiAgentPublishRuleResult.WithIssues(issues);
    }
}
