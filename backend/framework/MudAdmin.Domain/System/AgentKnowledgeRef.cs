using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>智能体版本与知识库的归一关系；复合主键同时承担唯一性约束。</summary>
public sealed class AgentKnowledgeRef : EntityBase
{
    public long AgentVersionId { get; set; }
    public long KnowledgeId { get; set; }

    public static AgentKnowledgeRef Create(long agentVersionId, long knowledgeId)
        => new() { AgentVersionId = agentVersionId, KnowledgeId = knowledgeId };
}
