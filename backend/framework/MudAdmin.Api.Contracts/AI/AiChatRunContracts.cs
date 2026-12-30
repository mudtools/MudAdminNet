using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 交互对话运行态生命周期状态：<c>running</c>（已登记，推进中）→ <c>stopping</c>（收到停止信号，等待安全边界收口）
/// → <c>stopped</c>（本轮按停止语义结束）；正常走完为 <c>completed</c>，失败为 <c>failed</c>。
/// <para>
/// 与长任务 Push 运行态（<see cref="AiPushTurnStatuses"/>）是两套真相源：本状态只描述进程内交互注册，
/// 不映射数据库行；停止模式复用 <see cref="AiPushStopModes"/>，避免第二套枚举。
/// </para>
/// </summary>
public static class AiChatRunStatuses
{
    /// <summary>执行中</summary>
    public const string Running = "running";

    /// <summary>停止中：信号已生效，等待下一个模型步安全边界收口</summary>
    public const string Stopping = "stopping";

    /// <summary>已停止（用户主动停止的终态）</summary>
    public const string Stopped = "stopped";

    /// <summary>已完成（正常终答）</summary>
    public const string Completed = "completed";

    /// <summary>失败（业务异常/上游错误终态）</summary>
    public const string Failed = "failed";

    /// <summary>可接受停止/追加信号的状态集合（仅 running）</summary>
    public static readonly IReadOnlySet<string> SignalAcceptedStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        Running
    };
}

/// <summary>交互运行控制错误码（闭合集合，与前端分流表共用；能复用 Push 词汇处一律复用其值）。</summary>
public static class AiChatRunErrorCodes
{
    /// <summary>无错误</summary>
    public const string None = "none";

    /// <summary>运行不存在</summary>
    public const string NotFound = "not_found";

    /// <summary>运行不在可接收信号的状态（已结束 / 未开始）</summary>
    public const string NotRunning = "run_not_active";

    /// <summary>并发冲突：同一运行已有其他请求生效（重复提交幂等拒绝）</summary>
    public const string Conflict = "conflict";

    /// <summary>停止模式非法（不在 graceful / immediate 集合内）</summary>
    public const string InvalidMode = "invalid_mode";

    /// <summary>追加内容为空或超过单条字节上限</summary>
    public const string InvalidInput = "invalid_input";

    /// <summary>追加被拒（超出条数/时间窗上限，或运行已进入终态）</summary>
    public const string InputRejected = "input_rejected";
}

/// <summary>分级停止请求：graceful 等当前步骤完成后停；immediate 尽快中断在途调用。</summary>
public sealed record AiChatRunStopRequest(
    [property: JsonPropertyName("mode")] string? Mode);

/// <summary>追加输入请求：去空白后非空、单条字节受限；仅运行中可追加。</summary>
public sealed record AiChatRunAppendRequest(
    [property: JsonPropertyName("content")] string Content);

/// <summary>
/// 交互运行控制结果：Applied=false 时 ErrorCode 说明原因，Status 为当前内存镜像状态。
/// 停止成功返回 <see cref="AiPushErrorCodes.None"/> 语义（ErrorCode=null）。
/// </summary>
public sealed record AiChatRunControlAck(
    [property: JsonPropertyName("applied")] bool Applied,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("errorCode")] string? ErrorCode);

/// <summary>交互运行快照（GET 查询与断线重连重渲染用；纯内存，不落库）。</summary>
public sealed record AiChatRunSnapshot(
    [property: JsonPropertyName("runId")] long RunId,
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("appendedCount")] int AppendedCount,
    [property: JsonPropertyName("startedAt")] DateTime StartedAt,
    [property: JsonPropertyName("lastActivityAt")] DateTime LastActivityAt);

/// <summary>
/// 交互对话运行控制端口（实现于 <c>MudAdmin.AI</c> 的进程内单例注册表）：停止 / 追加 / 状态查询。
/// <para>
/// 单飞与幂等由注册表内的句柄 CAS 保证：同一 run 的并发信号只生效一次；运行归属校验
/// （owner + 超管旁路）由调用方在授权层完成，本端口只回答「是否归属」。
/// </para>
/// </summary>
public interface IAiChatRunController
{
    /// <summary>分级停止；running → stopping，immediate 额外触发取消源。</summary>
    Task<AiChatRunControlAck> StopAsync(long runId, string mode, CancellationToken ct = default);

    /// <summary>追加输入；仅 running 入队，超限/终态按 input_rejected 语义拒绝。</summary>
    Task<AiChatRunControlAck> AppendAsync(long runId, string content, CancellationToken ct = default);

    /// <summary>查询运行快照；不存在返回 null（与越权在授权层同语义处理）。</summary>
    Task<AiChatRunSnapshot?> GetAsync(long runId, CancellationToken ct = default);

    /// <summary>
    /// 登记一次交互运行：服务端生成 runId 并捕获会话归属；总闸关闭或预览轮返回 null。
    /// 控制器在 SSE 入口调用，用于下发 <c>event: run</c> 与后续停止/追加定位。
    /// </summary>
    Task<AiChatRunSnapshot?> BeginAsync(string? sessionId, CancellationToken ct = default);

    /// <summary>
    /// 把已登记运行绑定到当前异步流（供规划/护栏经 <c>AiChatRunFlow</c> 读取）；运行不存在返回 null。
    /// 控制器在 <c>using</c> 作用域内绑定，流收尾还原父级上下文。
    /// </summary>
    IDisposable? Bind(long runId);

    /// <summary>运行产出会话标识后回填快照（首帧/回复到达时调用，幂等）。</summary>
    Task BindSessionAsync(long runId, string sessionId);

    /// <summary>运行结束统一移除并释放取消源（幂等）：状态置终态后由控制器在流收尾调用。</summary>
    Task FinishAsync(long runId, string status, CancellationToken ct = default);

    /// <summary>
    /// 归属判定：运行存在且其会话归属该用户时返回 true；运行不存在与越权同语义（均 false），
    /// 由调用方在授权层统一处理。超管旁路由调用方完成。
    /// </summary>
    Task<bool> IsOwnerAsync(long runId, long userId, CancellationToken ct = default);
}
