using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

/// <summary>关键字分类门：渲染 text 后按出边关键字顺序做包含匹配，首个命中互斥。</summary>
public sealed class CategorizeNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Categorize;

    /// <inheritdoc />
    public Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
        => AiBranchGateEvaluator.EvaluateAsync(context.Node, context, ct);
}
