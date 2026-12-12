using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Listeners;

/// <summary>
/// 监听器上下文（对应源 warm-flow <c>ListenerVariable</c>）：
/// 监听器可读写 <see cref="Variables"/>（引擎在派发后回写实例变量），
/// 也可改写 <see cref="Approvers"/> 调整下一节点的待办办理人（源端等价于改写 Task.permissionList）。
/// </summary>
public sealed class WorkflowListenerContext
{
    /// <summary>流程定义</summary>
    public required FlowDefinition Definition { get; init; }

    /// <summary>流程实例（发起阶段开始节点上的监听器为空）</summary>
    public FlowInstance? Instance { get; init; }

    /// <summary>监听器所属节点</summary>
    public FlowNode? Node { get; init; }

    /// <summary>当前办理的任务（发起/自动推进阶段为空）</summary>
    public FlowTask? Task { get; init; }

    /// <summary>本次流转的目标节点</summary>
    public IReadOnlyList<FlowNode> NextNodes { get; init; } = [];

    /// <summary>本次流转新建的待办任务</summary>
    public IReadOnlyList<FlowTask> NextTasks { get; init; } = [];

    /// <summary>流程变量（与引擎共用同一份可变字典）</summary>
    public required IDictionary<string, object?> Variables { get; init; }

    /// <summary>待办任务 id → 办理人 id；监听器可改写，引擎落库时按覆盖值重建办理人</summary>
    public required IDictionary<long, List<long>> Approvers { get; init; }

    /// <summary>申请人节点编码（源端 <c>flwCommonService.applyNodeCode</c>）</summary>
    public string? ApplyNodeCode { get; init; }

    /// <summary>办理人 id</summary>
    public string? Handler { get; init; }

    /// <summary>办理意见</summary>
    public string? Message { get; init; }

    /// <summary>跳转类型（PASS/REJECT/NONE）</summary>
    public string? SkipType { get; init; }

    /// <summary>listener_path 括号内的参数原文（源 <c>ListenerUtil.getListenerPath</c>）</summary>
    public string? ListenerParams { get; set; }
}
