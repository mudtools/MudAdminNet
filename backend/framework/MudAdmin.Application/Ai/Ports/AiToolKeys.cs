namespace MudAdmin.Application.Ai.Ports;

/// <summary>AI 工具稳定授权键。</summary>
public static class AiToolKeys
{
    public static string Builtin(string name) => $"builtin:{name}";

    public static string Business(string name) => $"business:{name}";

    public static string Mcp(string serverId, string toolName) => $"mcp:{serverId}:{toolName}";

    /// <summary>子智能体工具键（agent_{id}）：与业务工具同为需授权工具，不进入 MCP 暴露面。</summary>
    public static string Agent(long agentId) => $"agent:{agentId}";

    /// <summary>技能工具键（skill_{name}）：需角色授权，不进入 MCP 暴露面。</summary>
    public static string Skill(string name) => $"skill:{name}";
}
