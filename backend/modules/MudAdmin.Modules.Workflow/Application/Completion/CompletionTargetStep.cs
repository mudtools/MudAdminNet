using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链第 3 步：解析下一节点（通过/退回/任意跳转）、做落点白名单校验并展开网关分支。
/// 对应源 <c>getNextNode</c> + <c>getNextByCheckGateway</c> 两个组件。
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

        // 网关分支展开（源 getNextByCheckGateway）：退回直接落到目标节点，通过则按条件求值展开
        var nextNodes = context.Reject
            ? new List<FlowNode> { nextNode }
            : WorkflowPath.ExpandGateway(context.Nodes, context.Skips, nextNode, context.VariableMap, spelBeans)
                .ToList();

        context.NextNode = nextNode;
        context.NextNodes = nextNodes;
        context.TargetNode = nextNodes.FirstOrDefault() ?? nextNode;
        context.LastHis = lastHis;
    }
}
