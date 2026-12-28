using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Application.System;

/// <summary>读取关系表引用并解析版本配置；MCP 关系由 McpPublishRule 在规则阶段读取。</summary>
internal sealed class AiAgentPublishContextLoader(
    ISysAiAgentRepository repository,
    IAiAgentSubAgentStore subAgentStore,
    IAiAgentSkillStore skillStore)
{
    public async Task<AiAgentPublishContext> LoadAsync(SysAiAgent agent, SysAiAgentVersion version,
        CancellationToken ct)
    {
        // 子智能体引用只存关系表（快照 JSON 已剥离），发布体检必须回读，不能依赖 ConfigJson；
        // 回填值同时喂给配置解析，避免 hierarchical 快照因 JSON 无 ID 被 codec 误判为漏配。
        var subAgentIds = await subAgentStore.GetSubAgentIdsAsync(version.Id, ct);
        // 技能引用同为关系表唯一真相（快照 JSON 已剥离）：回读后喂给配置解析，
        // 并把冻结版本带到校验器做“内容是否已被替换”的诊断。
        var skillBindings = await skillStore.GetBindingsAsync(version.Id, ct);
        var draft = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = version.ConfigJson,
            KnowledgeIds = await repository.GetKnowledgeIdsAsync(version.Id, ct)
        }, subAgentIds, skillBindings.Select(binding => binding.SkillVersionId).ToArray());
        return new AiAgentPublishContext(
            agent,
            version,
            draft,
            subAgentIds,
            skillBindings,
            draft.Knowledge?.Ids ?? []);
    }
}
