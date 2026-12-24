using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Push 运行态生命周期状态：<c>idle</c>（无运行）→ <c>planning</c>（尝试准备）→ <c>active</c>（执行中）
/// → <c>stopping</c>（收到停止信号、等待安全边界收口）→ <c>idle</c>。
/// <para>
/// 状态权威在数据库行，内存态只做低延迟信号传递；<see cref="ActiveStatuses"/> 是「可接受 preempt」的集合，
/// 与 stopping 区分开，避免停止过程中仍被注入纠偏。
/// </para>
/// </summary>
public static class AiPushTurnStatuses
{
    /// <summary>空闲：本轮未开始或已结束（终态）</summary>
    public const string Idle = "idle";

    /// <summary>规划中：已登记运行态，尚未进入执行边界</summary>
    public const string Planning = "planning";

    /// <summary>执行中：正在推进（含工具调用）</summary>
    public const string Active = "active";

    /// <summary>停止中：停止信号已生效，等待安全边界收口并保留部分产物</summary>
    public const string Stopping = "stopping";

    /// <summary>可接受运行中信号的状态集合（planning / active）</summary>
    public static readonly IReadOnlySet<string> SignalAcceptedStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        Planning, Active
    };
}

/// <summary>分级停止模式：graceful 等当前步骤完成后停；immediate 尽快中断在途调用。</summary>
public static class AiPushStopModes
{
    /// <summary>优雅停止：当前模型/工具步骤完成后停在安全边界，保留部分产物</summary>
    public const string Graceful = "graceful";

    /// <summary>立即停止：向在途尝试注入取消，尽快中断并收尾</summary>
    public const string Immediate = "immediate";

    /// <summary>全部合法取值（校验与归一化共用）</summary>
    public static readonly IReadOnlyList<string> All = [Graceful, Immediate];

    /// <summary>归一化外部输入：空白按 graceful 处理；未知值原样返回由调用方拒绝。</summary>
    public static string Normalize(string? mode)
        => string.IsNullOrWhiteSpace(mode) ? Graceful : mode.Trim();
}

/// <summary>Push 信号结果错误码（闭合集合，维度与前端提示共用）。</summary>
public static class AiPushErrorCodes
{
    /// <summary>无错误</summary>
    public const string None = "none";

    /// <summary>运行不存在</summary>
    public const string NotFound = "not_found";

    /// <summary>运行不在可接收信号的状态（已结束 / 未开始）</summary>
    public const string NotRunning = "not_running";

    /// <summary>并发冲突：同一信号已有其他请求生效（幂等键重复提交）</summary>
    public const string Conflict = "conflict";

    /// <summary>纠偏超时未被应用（边界未在超时前到达，信号被忽略）</summary>
    public const string Timeout = "timeout";

    /// <summary>停止模式非法（不在 graceful / immediate 集合内）</summary>
    public const string InvalidMode = "invalid_mode";
}

/// <summary>运行中纠偏请求：用户在 Agent 推进过程中追加的指令，系统在安全边界注入续跑，历史保留。</summary>
public sealed record AiPushPreemptRequest(
    [property: JsonPropertyName("message")] string Message);

/// <summary>分级停止请求：graceful 保留部分产物；immediate 尽快中断在途调用。</summary>
public sealed record AiPushStopRequest(
    [property: JsonPropertyName("mode")] string? Mode);

/// <summary>信号下发结果：Applied=false 时 ErrorCode 说明原因，Status 为当前权威状态。</summary>
public sealed record AiPushTurnSignalResult(
    [property: JsonPropertyName("applied")] bool Applied,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("errorCode")] string? ErrorCode);

/// <summary>Push 运行态查询结果（状态帧与断线重连重渲染用）。</summary>
public sealed record AiPushTurnStateDto(
    [property: JsonPropertyName("runId")] long RunId,
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("turnNo")] int TurnNo,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("preemptPayloadJson")] string? PreemptPayloadJson,
    [property: JsonPropertyName("stopMode")] string? StopMode,
    [property: JsonPropertyName("updatedAt")] DateTime UpdatedAt);

/// <summary>
/// Push 运行控制端口（实现于 AI 运行时）：preempt / stop / 状态查询。
/// <para>
/// 单飞与幂等由实现侧 CAS 保证：同一 run 的并发信号只生效一次；
/// 运行归属校验（owner + 超管）由调用方在授权层完成，本端口只处理运行态语义。
/// </para>
/// </summary>
public interface IAiPushTurnController
{
    /// <summary>提交运行中纠偏；仅 planning/active 生效，写入后等待安全边界消费。</summary>
    Task<AiPushTurnSignalResult> PreemptAsync(long runId, string message, CancellationToken ct = default);

    /// <summary>分级停止；active/planning → stopping 并置停止信号。</summary>
    Task<AiPushTurnSignalResult> StopAsync(long runId, string mode, CancellationToken ct = default);

    /// <summary>查询运行态（库为准，内存信号不单独对外）。</summary>
    Task<AiPushTurnStateDto?> GetStateAsync(long runId, CancellationToken ct = default);

    /// <summary>
    /// 归属判定：运行存在且其会话归属该用户时返回 true；运行不存在与越权同语义（均 false），
    /// 由调用方在授权层统一处理。超管旁路由调用方完成，端口只回答「是否归属」。
    /// </summary>
    Task<bool> IsOwnerAsync(long runId, long userId, CancellationToken ct = default);
}
