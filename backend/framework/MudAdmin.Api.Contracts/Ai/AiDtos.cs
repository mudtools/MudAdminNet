using System.Globalization;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>聊天消息（role 取 system/user/assistant）</summary>
public sealed record AiChatMessage(string Role, string Content);

/// <summary>
/// 聊天请求（/ai/chat 与 /ai/chat/stream 共用）：
/// <paramref name="SessionId"/> 为空表示新会话，由服务端生成并回传；
/// <paramref name="ModelKey"/> 为空表示使用默认模型（见 /ai/config 的 defaultModelKey）。
/// </summary>
public sealed record AiChatRequest(string? SessionId, IReadOnlyList<AiChatMessage> Messages, string? ModelKey);

/// <summary>
/// 聊天响应（会话 id + 助手回复 + 实际使用的上游模型名）。
/// <para>
/// 降级可见性（P3）：<paramref name="ModelKey"/> 为实际服务的模型标识，
/// <paramref name="DegradedFrom"/> 非空表示"主模型在首字节前失败、已单层降级"，
/// 前端据此提示"已降级至 X"，绝不静默换模型。
/// </para>
/// </summary>
public sealed record AiChatReply(
    string SessionId,
    string Content,
    string Model,
    string? ModelKey = null,
    string? DegradedFrom = null);

/// <summary>可选模型（对话页下拉；只暴露展示所需字段，不含端点与密钥）</summary>
public sealed record AiModelOption(
    string ModelKey,
    string DisplayName,
    string? Provider,
    bool SupportsTools,
    bool IsDefault);

/// <summary>
/// AI 能力与运行时信息（前端据此决定展示对话区、模型下拉还是引导态）：
/// <paramref name="Enabled"/> = 总开关 <c>Ai:Enabled</c> 且至少有一个启用模型；
/// <paramref name="Tools"/> 为可用工具名（本地 AIFunction + 外部 MCP）；<paramref name="Models"/> 为启用模型清单；
/// <paramref name="UserDefaultModelKey"/> 为当前用户上次选择的模型（悬空/已停用时为 null，前端回落系统默认）。
/// </summary>
public sealed record AiRuntimeInfo(
    bool Enabled,
    string? DefaultModelKey,
    int MaxMessages,
    int SessionTtlMinutes,
    bool MultiAgent,
    IReadOnlyList<string> Tools,
    IReadOnlyList<AiModelOption> Models,
    string? UserDefaultModelKey = null);

/// <summary>保存用户默认模型（POST /ai/preference；模型必须存在且启用）</summary>
public sealed record AiPreferenceRequest(string? ModelKey);

/// <summary>单个模型的用量聚合（运营看板一行）</summary>
public sealed record AiUsageItem(
    string ModelKey,
    string? ModelName,
    int Calls,
    int Failures,
    int InputTokens,
    int OutputTokens,
    int AvgDurationMs);

/// <summary>
/// 用量总览（GET /ai/usage/overview）：
/// <paramref name="Days"/> 为统计窗口（含今天），成功率按调用次数计，降级次数单列。
/// </summary>
public sealed record AiUsageOverview(
    int Days,
    int TotalCalls,
    int Failures,
    double SuccessRate,
    int DegradedCalls,
    int InputTokens,
    int OutputTokens,
    int AvgDurationMs,
    IReadOnlyList<AiUsageItem> Items);

/// <summary>连通性测试结果（仅管理端可见；<paramref name="Message"/> 为上游错误摘要，已截断）</summary>
public sealed record AiModelTestResult(bool Success, long LatencyMs, string? Message);

/// <summary>
/// 连通性测试请求（管理端 <c>POST /ai/model/test</c>，保存前后共用）：
/// <para>
/// <c>BaseUrl</c> 与 <c>ModelName</c> 均非空 → <b>草稿路径</b>（不落库、不记用量、不进客户端缓存）；
/// 否则必须带 <c>Id</c> → 测试已落库模型。
/// </para>
/// <para>
/// <c>ApiKey</c> 必须是顶层属性：操作日志按顶层属性名排除（<c>OperLogMiddleware.ExcludeParams</c>）。
/// </para>
/// </summary>
public sealed record AiModelTestRequest(
    long? Id,
    string? BaseUrl,
    string? ModelName,
    string? ApiKey,
    int? TimeoutSeconds);

/// <summary>
/// 模型连通性测试端口（管理端 POST /ai/model/test）：
/// 复用对话链路的 <c>IChatClient</c>（同一超时/端点/密钥口径），不另写 HttpClient。
/// </summary>
public interface IAiModelProbe
{
    /// <summary>做一次最小调用（MaxOutputTokens=1），返回耗时与错误摘要（保存前草稿与已存模型共用）</summary>
    Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default);
}

/// <summary>AI 运行时信息端口（实现聚合 AiOptions + 已注册工具，避免控制器依赖 M.E.AI 类型）</summary>
public interface IAiRuntimeInfoProvider
{
    /// <summary>读取运行时信息（MCP 工具探测失败时退化为仅本地工具）</summary>
    Task<AiRuntimeInfo> GetAsync(CancellationToken ct = default);
}

/// <summary>
/// AI 会话存储端口（一期仅 Redis）：删除"当前用户"的会话快照。
/// 会话键必须按用户分区（见 <see cref="AiSessionKeys"/>），否则任意用户可凭 sessionId 续聊/清空他人会话。
/// </summary>
public interface IAiSessionStore
{
    /// <summary>删除当前登录用户的指定会话（不存在返回 false）</summary>
    Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default);
}

/// <summary>AI 会话键约定（写入方 MafAiChatClient 与删除方 AiSessionStore 必须共用）</summary>
public static class AiSessionKeys
{
    /// <summary>会话标识最大长度（防止构造超长键拖垮缓存）</summary>
    public const int MaxSessionIdLength = 64;

    /// <summary>拼装用户内会话键：ai:session:{userId}:{sessionId}</summary>
    public static string Key(long userId, string sessionId)
        => CacheConstants.AiSessionKeyPrefix + userId.ToString(CultureInfo.InvariantCulture) + ":" + sessionId;

    /// <summary>
    /// 会话标识是否合法：非空、限长、不含 ':'（分隔符会破坏 userId 分区，
    /// 例如传入 "1:x" 会被拼成别人的键）。写入与删除两侧必须同口径校验。
    /// </summary>
    public static bool IsValid(string? sessionId)
        => !string.IsNullOrWhiteSpace(sessionId)
           && sessionId.Length <= MaxSessionIdLength
           && !sessionId.Contains(':', StringComparison.Ordinal);
}

/// <summary>
/// 聊天客户端端口（对外契约；实现见 Infrastructure/Ai，基于 Microsoft Agent Framework 的 ChatClientAgent）。
/// 替换 Agent 实现（AIAgent/工作流/多智能体）不影响控制器与前端契约。
/// </summary>
public interface IAiChatClient
{
    /// <summary>发送一次对话（非流式）</summary>
    Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>
/// 流式增量（SSE data 负载：sessionId / 增量文本 / 是否结束）。
/// 每个帧都带 <paramref name="ModelKey"/>，首个帧即可让前端显示"当前模型"；
/// <paramref name="DegradedFrom"/> 非空表示本轮流式在首字节前降级（前端提示一次即可）。
/// </summary>
public sealed record AiChatStreamChunk(
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("delta")] string Delta,
    [property: JsonPropertyName("done")] bool Done,
    [property: JsonPropertyName("modelKey")] string? ModelKey = null,
    [property: JsonPropertyName("degradedFrom")] string? DegradedFrom = null);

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
