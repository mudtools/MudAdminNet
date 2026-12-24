namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 模型调用事件载荷：只记录<strong>元信息</strong>，不含原始响应正文——
/// 正文归节点输出（<c>node_finished</c>）与对话轮次，避免同一事实双写双计。
/// </summary>
public sealed record AiModelCallEvent(
    long RunId,
    string NodeId,
    string NodeType,
    string RequestedModelKey,
    string? ActualModelKey,
    int InputTokens,
    int OutputTokens,
    string? DegradedFrom,
    /// <summary>智能体节点的工具调用轮数；单次模型调用为 0。</summary>
    int ToolCalls,
    long DurationMs);

/// <summary>
/// 工具调用事件载荷：只记录摘要（名称与字符规模），
/// 结果正文以节点输出为准，不在事件表重复承载。
/// </summary>
public sealed record AiToolCallEvent(
    long RunId,
    string NodeId,
    string ToolName,
    int ArgumentsChars,
    int ResultChars,
    bool Failed,
    long DurationMs);

/// <summary>
/// 提案确认事件载荷：只记录提案主键、执行结论与单号，
/// 业务细节以提案表与审计为准。
/// </summary>
public sealed record AiProposalConfirmedEvent(
    long RunId,
    string NodeId,
    long ProposalId,
    bool Success,
    string? BillCode,
    long DurationMs);

/// <summary>
/// 执行事件写入端口（的细粒度补充）：由编排层在节点端口装饰器边界调用，
/// 与 <see cref="IExecutionEventStore"/> 同源落库；不承载节点起止等调度器事件。
/// </summary>
public interface IAiExecutionEventSink
{
    /// <summary>追加一条模型调用事件（元信息口径）。</summary>
    ValueTask ModelCalledAsync(AiModelCallEvent model, CancellationToken ct = default);

    /// <summary>追加工具调用与结果摘要事件。</summary>
    ValueTask ToolInvokedAsync(AiToolCallEvent tool, CancellationToken ct = default);

    /// <summary>追加一条写动作提案确认事件（幂等执行结论）。</summary>
    ValueTask ProposalConfirmedAsync(AiProposalConfirmedEvent proposal, CancellationToken ct = default);
}
