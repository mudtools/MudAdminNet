using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

/// <summary>等值分支门：渲染 source 后与各出边字面值比对，首个命中互斥。</summary>
public sealed class SwitchNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Switch;

    /// <inheritdoc />
    public Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
        => AiBranchGateEvaluator.EvaluateAsync(context.Node, context, ct);
}
