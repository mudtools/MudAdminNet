using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Replay;

/// <summary>
/// 回放状态重建端口：由 append-only 执行事件重建冻结画布，
/// 供确定性重放（冻结已完成节点输出）、任意事件点 fork 与两次运行 diff 使用。
/// <para>
/// 实现须为纯函数式：只读事件与编译图，不触发任何模型/工具/存储副作用。
/// </para>
/// </summary>
public interface IAiReplayStateBuilder
{
    /// <summary>
    /// 重建截至 <paramref name="throughSeq"/>（含）的冻结画布：节点输出、变量、令牌用量与完成集合。
    /// <paramref name="throughSeq"/> 为 0 时返回仅含运行标识的空画布。
    /// </summary>
    AiCanvasState BuildFrozen(AiCompiledWorkflow workflow, IReadOnlyList<AiExecutionEventRow> events,
        long throughSeq);
}

/// <summary>
/// 两次运行的差异明细：按节点对比输出正文、工具摘要与命中路由。
/// </summary>
public sealed record AiReplayNodeDiff(
    string NodeId,
    string? LeftContent,
    string? RightContent,
    string? LeftNextNodeId,
    string? RightNextNodeId,
    bool ContentChanged,
    bool RouteChanged,
    bool? ToolSequenceDiff = null,
    string? ErrorCodeLeft = null,
    string? ErrorCodeRight = null);

/// <summary>两次运行的 diff 汇总：一致节点数 + 逐节点差异。</summary>
public sealed record AiReplayDiffReport(
    long LeftRunId,
    long RightRunId,
    int EqualNodes,
    IReadOnlyList<AiReplayNodeDiff> Differences);
