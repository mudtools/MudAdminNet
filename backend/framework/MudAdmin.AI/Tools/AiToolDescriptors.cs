using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

using MudAdmin.AI;

namespace MudAdmin.AI.Tools;

/// <summary>工具描述符构造唯一入口：显示名解析与稳定授权键口径集中于此，来源不各自拼装。</summary>
internal static class AiToolDescriptors
{
    public static AiToolDescriptor Business(string name, string description, bool writesData = false)
        => Create(name, "业务", AiToolKeys.Business(name), description, requiresGrant: true, writesData);

    public static AiToolDescriptor Builtin(string name, string description, bool writesData = false)
        => Create(name, "内置", AiToolKeys.Builtin(name), description, requiresGrant: false, writesData);

    public static AiToolDescriptor Agent(long agentId, string name, string description)
        => Create(AiToolCatalog.AgentToolName(agentId), "子智能体", AiToolKeys.Agent(agentId),
            description, requiresGrant: true);

    public static AiToolDescriptor Skill(string skillName, string toolName, string description)
        => Create(toolName, "技能", AiToolKeys.Skill(skillName), description, requiresGrant: true);

    /// <summary>知识检索工具：只读、需授权；授权键与具体知识库解耦，全端恒定登记。</summary>
    public static AiToolDescriptor Retrieval(string name, string description)
        => Create(name, "知识检索", AiToolKeys.Retrieval(name), description, requiresGrant: true);

    /// <summary>技能资源读取工具：授权键全端恒定，与具体技能解耦，保证零启用技能时也可被授权。</summary>
    public static AiToolDescriptor SkillResource(string toolName, string description)
        => Create(toolName, "技能", AiToolKeys.SkillResourceRead, description, requiresGrant: true);

    public static AiToolDescriptor Mcp(string serverId, AIFunction function)
        => Create(function.Name, "MCP", AiToolKeys.Mcp(serverId, function.Name),
            function.Description ?? string.Empty, requiresGrant: true);

    private static AiToolDescriptor Create(string name, string source, string toolKey, string description,
        bool requiresGrant, bool writesData = false)
        => new(name, AiToolDisplayNames.Resolve(name), description, source, toolKey, requiresGrant, writesData);
}
