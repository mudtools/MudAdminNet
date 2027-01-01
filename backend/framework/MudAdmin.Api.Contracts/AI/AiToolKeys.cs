namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// AI 工具稳定授权键：AI 适配器、应用层执行器与 Workflow 模块执行器共用同一口径，
/// 避免跨程序集各拼一次前缀导致提案路由失配。
/// </summary>
public static class AiToolKeys
{
    public const string BuiltinKeyPrefix = "builtin:";
    public const string BusinessKeyPrefix = "business:";
    public const string McpKeyPrefix = "mcp:";
    public const string SkillKeyPrefix = "skill:";
    public const string AgentKeyPrefix = "agent:";
    public const string RetrievalKeyPrefix = "retrieval:";
    public const string WebKeyPrefix = "web:";
    public const string SandboxKeyPrefix = "sandbox:";

    public static string Builtin(string name) => $"{BuiltinKeyPrefix}{name}";

    public static string Business(string name) => $"{BusinessKeyPrefix}{name}";

    public static string Mcp(string serverId, string toolName) => $"{McpKeyPrefix}{serverId}:{toolName}";

    /// <summary>子智能体工具键（agent_{id}）：与业务工具同为需授权工具，不进入 MCP 暴露面。</summary>
    public static string Agent(long agentId) => $"{AgentKeyPrefix}{agentId}";

    /// <summary>技能工具键（skill_{name}）：需角色授权，不进入 MCP 暴露面。</summary>
    public static string Skill(string name) => $"{SkillKeyPrefix}{name}";

    /// <summary>技能资源读取工具键（skill:read-resource）：需角色授权，全端恒定登记。</summary>
    public const string SkillResourceRead = "skill:read-resource";

    /// <summary>知识检索工具键（retrieval:{name}）：只读、需角色授权，不进入 MCP 暴露面。</summary>
    public static string Retrieval(string name) => $"{RetrievalKeyPrefix}{name}";

    /// <summary>通用信息工具键（web:{name}）：Web 搜索/抓取，只读、需角色授权，出站受 Outbound:AiWebSearch 约束。</summary>
    public static string Web(string name) => $"{WebKeyPrefix}{name}";

    /// <summary>只读 SQL 查询工具键（sql:query）：需角色授权，不进入 MCP 暴露面。</summary>
    public const string SqlQuery = "sql:query";

    /// <summary>代码沙箱工具键（sandbox:execute_code）：需角色授权，默认关闭，不进入 MCP 暴露面。</summary>
    public const string SandboxExecuteCode = "sandbox:execute_code";

    public static bool IsMcpToolKey(string? toolKey)
        => toolKey?.StartsWith(McpKeyPrefix, StringComparison.Ordinal) == true;

    public static bool IsSubAgentToolKey(string? toolKey)
        => toolKey?.StartsWith(AgentKeyPrefix, StringComparison.Ordinal) == true;

    public static bool IsSkillToolKey(string? toolKey)
        => toolKey?.StartsWith(SkillKeyPrefix, StringComparison.Ordinal) == true;

    /// <summary>普通工具（非 MCP/子智能体/技能）：toolMode 与 allowWriteTools 仅作用于该类工具。</summary>
    public static bool IsNormalToolKey(string? toolKey)
        => !string.IsNullOrEmpty(toolKey) && !IsMcpToolKey(toolKey)
           && !IsSubAgentToolKey(toolKey) && !IsSkillToolKey(toolKey);
}
