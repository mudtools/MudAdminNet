using System.Globalization;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 技能引用校验：绑定版本或所属技能不存在 / 已删除 / 已停用直接阻断；
/// 绑定版本落后最新版本时给出非阻断 Warning（可在智能体编排中升级）。
/// </summary>
internal sealed class SkillPublishRule(
    IEnumerable<ISysAiSkillRepository> skillRepositories,
    IEnumerable<ISysAiSkillVersionRepository> skillVersionRepositories,
    IEnumerable<IAiToolGrantProvider> toolGrantProviders,
    IEnumerable<IAiMcpServerDirectory> mcpServerDirectories) : IAiAgentPublishRule
{
    private readonly ISysAiSkillRepository? _skillRepository =
        AiCapabilityResolver.SingleOrNone(skillRepositories, "技能仓储");

    private readonly ISysAiSkillVersionRepository? _skillVersionRepository =
        AiCapabilityResolver.SingleOrNone(skillVersionRepositories, "技能版本仓储");

    private readonly IAiToolGrantProvider? _toolGrantProvider =
        AiCapabilityResolver.SingleOrNone(toolGrantProviders, "工具有效授权");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        if (context.SkillBindings.Count == 0)
        {
            return AiAgentPublishRuleResult.Empty;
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

        // MCP 只做依赖可见性：目录为空集合时静默跳过（与工具授权同口径，不阻断发布）
        var mcpServerDirectory = AiCapabilityResolver.SingleOrNone(mcpServerDirectories, "MCP 服务目录");
        HashSet<long>? enabledMcpServerIds = null;

        var resolved = new List<(string Name, AiSkillMetadata Metadata)>();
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
            // 技能声明的 MCP 依赖仅做可见性提示：装配仍以智能体快照为准，此处只确认依赖的目录可达
            var mcpServerIds = version.GetMetadata().McpServerIds;
            if (mcpServerDirectory is not null && mcpServerIds.Count > 0)
            {
                enabledMcpServerIds ??= (await mcpServerDirectory.ListEnabledAsync(ct))
                    .Select(server => server.Id).ToHashSet();
                // 声明值必须是合法 ID；非法声明按不可用处理，提示中保留原始文本便于修正
                var unavailableMcpServers = mcpServerIds.Where(id =>
                    !long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    || !enabledMcpServerIds.Contains(parsed)).ToArray();
                if (unavailableMcpServers.Length > 0)
                {
                    issues.Add(AiAgentPublishIssues.Warning("skill_mcp_unavailable",
                        $"技能「{skill.Name}」依赖的 MCP 服务不存在或已停用：{string.Join("、", unavailableMcpServers)}"));
                }
            }

            // 绑定技能若未授权给任何角色，非超管运行期将看不到该技能工具（超管旁路），给出不阻断的 Warning
            if (grantedToolKeys is not null && !grantedToolKeys.Contains(AiToolKeys.Skill(skill.Name)))
            {
                issues.Add(AiAgentPublishIssues.Warning("skill_not_granted",
                    $"技能「{skill.Name}」未授权给任何角色，普通用户运行期将看不到该技能工具（超级管理员不受影响）"));
            }
            // 技能声明的工具依赖不在全量已授权键中：运行时会出现“技能可见但工具不可用”的静默失败，提示不阻断
            var boundTools = version.GetMetadata().BoundTools;
            if (grantedToolKeys is not null && boundTools.Count > 0)
            {
                var missingTools = boundTools.Where(toolKey => !grantedToolKeys.Contains(toolKey)).ToArray();
                if (missingTools.Length > 0)
                {
                    issues.Add(AiAgentPublishIssues.Warning("skill_tool_not_granted",
                        $"技能「{skill.Name}」声明的工具未授权给任何角色：{string.Join("、", missingTools)}"));
                }
            }
            resolved.Add((skill.Name, version.GetMetadata()));
        }

        // 绑定技能之间用途重叠（共同意图 + 标签高相似）只提示不阻断，供编排时精简技能集
        var conflicts = AiSkillConflictDetector.FindConflicts(
            resolved.Select(item => item.Metadata).ToList(), resolved.Select(item => item.Name).ToList());
        foreach (var conflict in conflicts)
        {
            issues.Add(AiAgentPublishIssues.Warning(AiSkillConflictDetector.IssueCode,
                $"技能「{conflict.LeftName}」与「{conflict.RightName}」用途重叠：{conflict.Reason}"));
        }
        return AiAgentPublishRuleResult.WithIssues(issues);
    }
}
