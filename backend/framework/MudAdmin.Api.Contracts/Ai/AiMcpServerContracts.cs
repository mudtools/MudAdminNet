namespace MudAdmin.Api.Contracts.Ai;

/// <summary>运行时使用的已启用 MCP 服务连接；Headers/Environment 仅在服务端内存中传递。</summary>
public sealed record AiMcpServerConnection(
    long Id,
    string Name,
    string Endpoint,
    IReadOnlyDictionary<string, string> Headers,
    int Version,
    string TransportType = "auto",
    string? Command = null,
    IReadOnlyList<string>? Arguments = null,
    IReadOnlyDictionary<string, string>? Environment = null);

/// <summary>AI 运行时读取已启用 MCP 服务的唯一目录。</summary>
public interface IAiMcpServerDirectory
{
    Task<IReadOnlyList<AiMcpServerConnection>> ListEnabledAsync(CancellationToken ct = default);
}
