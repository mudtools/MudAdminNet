namespace MudAdmin.Api.Contracts.Ai;

/// <summary>AI 会话键约定（写入方与删除方共用同一合法性口径）</summary>
public static class AiSessionKeys
{
    /// <summary>会话标识最大长度（防止构造超长键拖垮缓存）</summary>
    public const int MaxSessionIdLength = 64;

    /// <summary>会话标识是否合法：非空、限长、不含 ':'（分隔符会破坏用户分区，如 "1:x" 会拼成别人的键）；写入与删除两侧同口径校验。</summary>
    public static bool IsValid(string? sessionId)
        => !string.IsNullOrWhiteSpace(sessionId)
           && sessionId.Length <= MaxSessionIdLength
           && !sessionId.Contains(':', StringComparison.Ordinal);
}

/// <summary>聊天客户端端口（对外契约，实现见 Infrastructure/Ai）：替换 Agent 实现不影响控制器与前端契约。</summary>
public interface IAiChatClient
{
    /// <summary>发送一次对话（非流式）</summary>
    Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>流式聊天端口：与 IAiChatClient 同一 Agent/会话实现，区别在于增量下发。</summary>
public interface IAiChatStreamClient
{
    /// <summary>流式对话（每个增量一个 chunk，最后一个 Done=true 携带会话 id）</summary>
    IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>内置工具服务（AIFunction 与 McpServerTool 共用同一实现，避免两套口径）：只暴露稳定文本结果，协议由调用方各自包装。</summary>
public interface IAiToolService
{
    /// <summary>当前登录用户信息（JSON 文本）</summary>
    string GetCurrentUserJson();

    /// <summary>服务端当前时间（JSON 文本）</summary>
    string GetServerTimeJson();
}
