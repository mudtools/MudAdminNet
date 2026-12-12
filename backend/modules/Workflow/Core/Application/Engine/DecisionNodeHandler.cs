using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 规则集节点处理器（穿透节点）：按顺序匹配首条命中规则（else 兜底）→ 执行命中规则的变量赋值 →
/// 路由到该规则声明的目标节点。不产生待办，也不进入网关条件求值。
/// </summary>
public sealed class DecisionNodeHandler(IWorkflowSpelBeanResolver spelBeans) : IWorkflowNodeHandler
{
    public string Kind => WorkflowNodeKind.Decision;

    public Task<WorkflowNodeResult> TryExecuteAsync(WorkflowNodeContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var config = WorkflowDecisionConfig.Parse(context.Node)
                     ?? throw new DomainException($"节点【{context.Node.NodeCode}】不是规则集节点");
        var rule = config.Match(context.Variables, spelBeans);
        WorkflowDecisionConfig.ApplyAssignments(rule, context.Variables, spelBeans);
        return Task.FromResult(WorkflowNodeResult.Route(rule.Target));
    }
}
