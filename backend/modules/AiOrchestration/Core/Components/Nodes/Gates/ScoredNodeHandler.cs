using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

/// <summary>评分分档门：渲染 score 为数值后按出边 band 区间顺序命中，首个命中互斥。</summary>
public sealed class ScoredNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Scored;

    /// <inheritdoc />
    public Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
        => AiBranchGateEvaluator.EvaluateAsync(context.Node, context, ct);
}
