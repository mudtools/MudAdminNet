using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 条件分支门：表达式求值语义统一收敛到 <see cref="AiBranchGateEvaluator"/>；
/// 未命中且无默认边时由调度器按 failFast 收敛，本处理器不做二次策略判断。
/// </summary>
public sealed class ConditionNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Condition;

    /// <inheritdoc />
    public Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
        => AiBranchGateEvaluator.EvaluateAsync(context.Node, context, ct);
}
