using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>自动化节点处理器（穿透节点）：执行 node.ext 上的 http/variable/message 动作后继续推进。</summary>
public sealed class AutomationNodeHandler(WorkflowAutomationExecutor automation) : IWorkflowNodeHandler
{
    public string Kind => WorkflowNodeKind.Automation;

    public async Task<WorkflowNodeResult> TryExecuteAsync(WorkflowNodeContext context, CancellationToken ct)
    {
        await automation.ExecuteAsync(context.Node, context.Variables, ct);
        return WorkflowNodeResult.Continue;
    }
}
