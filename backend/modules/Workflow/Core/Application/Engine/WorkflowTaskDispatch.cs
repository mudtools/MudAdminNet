using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 新建待办后的固定派发序列（唯一实现）：Assignment 监听器 → 提交办理人覆盖 → 兜底办理人 → Finish 监听器 → 建任务派发。
/// <para>
/// 事务语义：调用方负责事务边界；本方法只是把"监听器顺序 + 办理人落实 + 派发"收口，
/// 人工办理、自动推进与边界事件三条路径共用，避免复制后顺序漂移。
/// </para>
/// </summary>
internal static class WorkflowTaskDispatch
{
    public static async Task ExecuteAsync(WorkflowNextTaskPlanner planner, WorkflowListenerDispatcher listeners,
        FlowDefinition definition, FlowInstance instance, FlowNode? currentNode, FlowTask? task,
        IReadOnlyList<FlowNode> nextNodes, NextTaskPlan plan, Dictionary<string, object?> variables,
        string applyNodeCode, string handler, string? message, string skipType, CancellationToken ct)
    {
        var desiredApprovers = new Dictionary<long, List<long>>(plan.Approvers);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = currentNode,
            Task = task,
            NextNodes = nextNodes,
            NextTasks = plan.Tasks,
            Variables = variables,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNodeCode,
            Handler = handler,
            Message = message,
            SkipType = skipType
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await planner.ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await planner.DispatchCreateAsync(definition, instance, nextNodes, plan.Tasks, variables, applyNodeCode,
            handler, message, skipType, ct);
    }
}
