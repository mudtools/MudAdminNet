using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

using MudAdmin.AI;

namespace MudAdmin.AI.Tools;

/// <summary>工具描述符构造唯一入口：显示名解析、并发能力与稳定授权键口径集中于此，来源不各自拼装。</summary>
internal static class AiToolDescriptors
{
    public static AiToolDescriptor Business(string name, string description, bool writesData = false)
        => Create(name, "业务", AiToolKeys.Business(name), description, requiresGrant: true, writesData,
            writesData ? AiToolCapability.WritesFiles : AiToolCapability.ReadOnly);

    public static AiToolDescriptor Builtin(string name, string description, bool writesData = false)
        => Create(name, "内置", AiToolKeys.Builtin(name), description, requiresGrant: false, writesData,
            writesData ? AiToolCapability.WritesFiles : AiToolCapability.ReadOnly);

    public static AiToolDescriptor Agent(long agentId, string name, string description)
        => Create(AiToolCatalog.AgentToolName(agentId), "子智能体", AiToolKeys.Agent(agentId),
            description, requiresGrant: true, capability: AiToolCapability.WritesFiles);

    public static AiToolDescriptor Skill(string skillName, string toolName, string description)
        => Create(toolName, "技能", AiToolKeys.Skill(skillName), description, requiresGrant: true,
            capability: AiToolCapability.WritesFiles);

    /// <summary>知识检索工具：只读、需授权；授权键与具体知识库解耦，全端恒定登记。</summary>
    public static AiToolDescriptor Retrieval(string name, string description)
        => Create(name, "知识检索", AiToolKeys.Retrieval(name), description, requiresGrant: true,
            capability: AiToolCapability.ReadOnly);

    /// <summary>技能资源读取工具：授权键全端恒定，与具体技能解耦，保证零启用技能时也可被授权。</summary>
    public static AiToolDescriptor SkillResource(string toolName, string description)
        => Create(toolName, "技能", AiToolKeys.SkillResourceRead, description, requiresGrant: true,
            capability: AiToolCapability.ReadOnly);

    /// <summary>通用信息工具（web_search/web_fetch）：只读、需授权，出站经 Outbound:AiWebSearch。</summary>
    public static AiToolDescriptor Information(string name, string description)
        => Create(name, "信息检索", AiToolKeys.Web(name), description, requiresGrant: true,
            capability: AiToolCapability.Network);

    /// <summary>只读 SQL 查询工具：需授权；SELECT-only 由服务侧强制。</summary>
    public static AiToolDescriptor SqlQuery(string name, string description)
        => Create(name, "信息检索", AiToolKeys.SqlQuery, description, requiresGrant: true,
            capability: AiToolCapability.ReadOnly);

    /// <summary>代码沙箱工具：需授权；默认关闭，关闭时不登记。</summary>
    public static AiToolDescriptor Sandbox(string name, string description)
        => Create(name, "代码沙箱", AiToolKeys.SandboxExecuteCode, description, requiresGrant: true,
            capability: AiToolCapability.ExecutesCode);

    public static AiToolDescriptor Mcp(string serverId, AIFunction function)
        => Create(function.Name, "MCP", AiToolKeys.Mcp(serverId, function.Name),
            function.Description ?? string.Empty, requiresGrant: true, capability: AiToolCapability.WritesFiles);

    private static AiToolDescriptor Create(string name, string source, string toolKey, string description,
        bool requiresGrant, bool writesData = false, AiToolCapability? capability = null)
        => new(name, AiToolDisplayNames.Resolve(name), description, source, toolKey, requiresGrant, writesData,
            capability);
}
