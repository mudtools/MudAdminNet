using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>智能体版本与 MCP 服务的归一关系；版本与服务组合唯一。</summary>
public sealed class SysAiAgentMcpRef : AuditableEntity
{
    public long Id { get; set; }

    public long AgentVersionId { get; set; }

    public long McpServerId { get; set; }

    public static SysAiAgentMcpRef Create(long agentVersionId, long mcpServerId, long id)
    {
        if (agentVersionId <= 0)
        {
            throw new DomainException("智能体版本主键不能为空");
        }
        if (mcpServerId <= 0)
        {
            throw new DomainException("MCP 服务主键不能为空");
        }
        if (id <= 0)
        {
            throw new DomainException("MCP 引用主键不能为空");
        }
        return new SysAiAgentMcpRef
        {
            Id = id,
            AgentVersionId = agentVersionId,
            McpServerId = mcpServerId
        };
    }
}
