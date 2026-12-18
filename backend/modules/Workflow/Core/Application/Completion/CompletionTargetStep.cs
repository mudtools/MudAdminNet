using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链第 3 步：解析下一节点（通过/退回/任意跳转）、做落点白名单校验并展开网关分支。
/// </summary>
public sealed class CompletionTargetStep(
    IFlowEngineRepository runtime,
    IWorkflowSpelBeanResolver spelBeans) : IWorkflowCompletionStep
{
    public int Order => 300;

    public async Task ExecuteAsync(WorkflowCompletionContext context, CancellationToken ct)
    {
        var bo = context.Request;
        var task = context.Task;
        var instance = context.Instance;

        FlowNode nextNode;
        FlowHisTask? lastHis = null;
        if (!string.IsNullOrWhiteSpace(bo.TargetNodeCode))
        {
            var targetNodeCode = bo.TargetNodeCode.Trim();
            if (context.Reject)
            {
                // 退回：只允许落到已办理过或图中位于当前节点之前的节点，防止借退回向前跳审批
                var visited = await runtime.GetVisitedNodeCodesAsync(instance.Id, ct);
                WorkflowPath.EnsureBackTargetAllowed(context.Skips, task.NodeCode, targetNodeCode, visited);
            }
            else
            {
                // 任意跳转：只允许节点的直接 PASS 后继或显式 anyNodeSkip，防止绕过审批
                WorkflowPath.EnsureSkipTargetAllowed(context.Skips, context.CurrentNode, targetNodeCode);
            }
            nextNode = WorkflowPath.ResolveNextNode(context.Nodes, context.Skips, task.NodeCode,
                context.SkipType, targetNodeCode);
        }
        else if (context.Reject)
        {
            lastHis = await runtime.GetLatestBetweenHisTaskAsync(instance.Id, task.NodeCode, ct);
            nextNode = WorkflowPath.ResolveBackNode(context.Nodes, context.Skips, task.NodeCode, lastHis?.NodeCode)
                       ?? throw new DomainException("未找到可退回的节点");
        }
        else
        {
            nextNode = WorkflowPath.ResolveNextNode(context.Nodes, context.Skips, task.NodeCode,
                context.SkipType, null);
        }

        if (context.Reject && string.Equals(nextNode.NodeCode, task.NodeCode, StringComparison.Ordinal))
        {
            throw new DomainException("退回落点不能是当前节点，请选择其它退回目标");
        }

        // 退回目标必须能产生待办：上游白名单会放行子流程/网关等不产生待办的祖先节点，
        // 落到这些节点会把实例误置终态或在待办计划上越界
        if (context.Reject)
        {
            WorkflowNextTaskPlanner.EnsureApprovalTarget(nextNode, "退回");
        }

        // 并行/包容汇聚网关：先登记到达，由引擎在最后一条分支到达后再展开下游，
        // 否则每条分支都会各自展开一次汇聚网关，给同一节点重复派办；
        // 分支内的互斥小菱形（如条件网关结束点）会穿透，直到首个汇聚网关或普通节点。
        var expanded = context.Reject
            ? new List<FlowNode> { nextNode }
            : WorkflowPath.ExpandUntilJoin(context.Nodes, context.Skips, nextNode, context.VariableMap, spelBeans)
                .ToList();
        if (!context.Reject && expanded.Count == 1 && WorkflowPath.IsJoinGateway(expanded[0], context.Skips))
        {
            var joinNode = expanded[0];
            context.JoinNode = joinNode;
            context.NextNode = joinNode;
            context.NextNodes = [joinNode];
            context.TargetNode = joinNode;
            context.LastHis = lastHis;
            return;
        }

        context.NextNode = nextNode;
        context.NextNodes = expanded;
        context.TargetNode = expanded.FirstOrDefault() ?? nextNode;
        context.LastHis = lastHis;
    }
}
