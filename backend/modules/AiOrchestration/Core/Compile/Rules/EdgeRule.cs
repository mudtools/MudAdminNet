using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// 边语义规则：边类型合法性、端点存在性、自环与重复边；产出 <see cref="CompileContext.Edges"/>。
/// </summary>
internal sealed class EdgeRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        var edges = new List<AiCompiledEdge>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in context.Dsl.Edges)
        {
            if (string.IsNullOrWhiteSpace(edge.Kind) || !AiEdgeKinds.All.Contains(edge.Kind))
            {
                context.Issues.Add(context.Issue(edge.From, "edges.kind", AiWorkflowCompileCodes.EdgeKindUnknown,
                    $"未知边语义：{edge.Kind}"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(edge.From) || string.IsNullOrWhiteSpace(edge.To)
                || !context.Nodes.ContainsKey(edge.From) || !context.Nodes.ContainsKey(edge.To))
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeNodeMissing,
                    $"边引用了不存在的节点：{edge.From} → {edge.To}"));
                continue;
            }

            if (string.Equals(edge.From, edge.To, StringComparison.Ordinal))
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeSelfLoop,
                    $"存在自环边：{edge.From}"));
                continue;
            }

            var key = $"{edge.From}|{edge.To}|{edge.Kind}";
            if (!seen.Add(key))
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.EdgeDuplicate,
                    $"存在重复边：{edge.From} → {edge.To}（{edge.Kind}）"));
                continue;
            }

            edges.Add(new AiCompiledEdge(edge.From, edge.To, edge.Kind, edge.Condition, edge.DataFrom));
        }

        context.Edges = edges;
    }
}
