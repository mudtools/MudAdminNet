namespace MudAdmin.Application.Ai.Ports;

/// <summary>AI 工具稳定授权键。</summary>
public static class AiToolKeys
{
    public static string Builtin(string name) => $"builtin:{name}";

    public static string Business(string name) => $"business:{name}";

    public static string Mcp(string serverId, string toolName) => $"mcp:{serverId}:{toolName}";
}
