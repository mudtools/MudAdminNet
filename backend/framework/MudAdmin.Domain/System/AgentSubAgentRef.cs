using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 智能体版本与子智能体的归一关系（复合主键承担唯一性约束）。
/// <para>
/// 引用关系表是子智能体引用的<b>唯一真相</b>；发布快照 JSON 不保存子智能体 ID
/// （与知识库/MCP 引用同口径），运行期由关系表按发布版本回填。
/// </para>
/// </summary>
public sealed class AgentSubAgentRef : EntityBase
{
    public long AgentVersionId { get; set; }

    public long SubAgentId { get; set; }

    public static AgentSubAgentRef Create(long agentVersionId, long subAgentId)
        => new() { AgentVersionId = agentVersionId, SubAgentId = subAgentId };
}
