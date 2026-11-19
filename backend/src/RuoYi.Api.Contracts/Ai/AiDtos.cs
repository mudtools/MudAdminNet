using System.Text.Json.Serialization;

namespace RuoYi.Api.Contracts.Ai;

/// <summary>聊天消息（role 取 system/user/assistant）</summary>
public sealed record AiChatMessage(string Role, string Content);

/// <summary>
/// 聊天请求（对应源 /snail-ai 的聊天入参精简版）：
/// <paramref name="SessionId"/> 为空表示新会话，由服务端生成并回传。
/// </summary>
public sealed record AiChatRequest(string? SessionId, IReadOnlyList<AiChatMessage> Messages, string? AgentCode);

/// <summary>聊天响应（会话 id + 助手回复 + 实际使用的模型）</summary>
public sealed record AiChatReply(string SessionId, string Content, string Model);

/// <summary>AI 能力开关与模型信息（前端据此决定是否展示聊天入口）</summary>
public sealed record AiRuntimeInfo(bool Enabled, string Model);

/// <summary>
/// 聊天客户端端口（对外契约；实现见 Infrastructure/Ai，基于 Microsoft Agent Framework 的 ChatClientAgent）。
/// 替换 Agent 实现（AIAgent/工作流/多智能体）不影响控制器与前端契约。
/// </summary>
public interface IAiChatClient
{
    /// <summary>发送一次对话（非流式）</summary>
    Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>流式增量（SSE data 负载：sessionId / 增量文本 / 是否结束）</summary>
public sealed record AiChatStreamChunk(
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("delta")] string Delta,
    [property: JsonPropertyName("done")] bool Done);

/// <summary>
/// 流式聊天端口（docs §3.2：SSE/AI 流式响应用 IAsyncEnumerable）：
/// 与 <see cref="IAiChatClient"/> 同一 Agent/会话实现，区别在于增量下发。
/// </summary>
public interface IAiChatStreamClient
{
    /// <summary>流式对话（每个增量一个 chunk，最后一个 Done=true 携带会话 id）</summary>
    IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>
/// 内置工具服务（Agent 的 AIFunction 与 MCP 的 McpServerTool 共用同一实现，避免两套口径）：
/// 只暴露稳定的文本结果，工具协议（AIFunction/MCP）由调用方各自包装。
/// </summary>
public interface IAiToolService
{
    /// <summary>当前登录用户信息（JSON 文本）</summary>
    string GetCurrentUserJson();

    /// <summary>服务端当前时间（JSON 文本）</summary>
    string GetServerTimeJson();
}
