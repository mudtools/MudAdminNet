namespace MudAdmin.Modules.AiOrchestration.Runtime.Replay;

/// <summary>
/// 带可回放脱敏载荷的模型事件参数：Source 为 model / agent（区分模型直调与智能体调用），
/// ResponseContent 为脱敏后按 UTF-8 字节上限截断的正文，ResponseDigest 对完整脱敏正文计算。
/// <para>
/// Failed/ErrorCode 仅失败路径携带：失败调用的「正文」是错误消息，回放必须按同一错误码抛错收敛；
/// 且失败调用同样占用 callIndex，否则同节点后续成功调用的录制序号整体前移，回放与源运行对不上。
/// </para>
/// </summary>
public sealed record AiModelReplayEvent(
    string NodeId,
    string NodeType,
    string RequestedModelKey,
    string? ActualModelKey,
    int InputTokens,
    int OutputTokens,
    string? DegradedFrom,
    int ToolCalls,
    long DurationMs,
    int CallIndex,
    string Source,
    string? ModelKey,
    string RequestDigest,
    string ResponseContent,
    string ResponseDigest,
    bool Truncated,
    bool Failed = false,
    string? ErrorCode = null);

/// <summary>带可回放脱敏载荷的工具结果事件参数：Content 为脱敏并截断后的正文或错误消息。</summary>
public sealed record AiToolReplayEvent(
    string NodeId,
    string ToolName,
    int ArgumentsChars,
    int ResultChars,
    bool Failed,
    long DurationMs,
    int CallIndex,
    string ArgumentsDigest,
    string Content,
    string ContentDigest,
    string? ErrorCode,
    bool Truncated);

/// <summary>
/// 模块内回放事件写入通道：由持久化观察者实现，把 replay 载荷写入 model_call / tool_result 的 PayloadJson；
/// 不进入 Contracts，避免把脱敏正文扩散到跨程序集元信息契约。
/// </summary>
public interface IAiReplayEventSink
{
    ValueTask ModelReplayAsync(AiModelReplayEvent model, CancellationToken ct = default);

    ValueTask ToolReplayAsync(AiToolReplayEvent tool, CancellationToken ct = default);
}
