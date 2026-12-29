using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Expressions;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// 分支门规则：门节点出边存在性、branch 语义排他、默认边唯一，以及各门型的条件表达式语法与引用校验。
/// </summary>
internal sealed class BranchRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        var nodes = context.Nodes;
        foreach (var node in nodes.Values.Where(static node => AiGateConditions.IsGate(node.Type)))
        {
            if (!context.Edges.Any(edge => edge.From == node.NodeId))
            {
                context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                    "分支门必须至少有一条出边"));
            }
        }

        foreach (var group in context.Edges.GroupBy(static edge => edge.From, StringComparer.Ordinal))
        {
            if (!nodes.TryGetValue(group.Key, out var node))
            {
                continue;
            }

            var branchEdges = group.Where(static edge => edge.Kind == AiEdgeKinds.Branch).ToArray();
            if (AiGateConditions.IsGate(node.Type))
            {
                if (!group.Any())
                {
                    context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门必须至少有一条出边"));
                }

                if (group.Any(static edge => edge.Kind != AiEdgeKinds.Branch))
                {
                    context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门的出边必须全部声明为 branch 语义"));
                }

                var defaultEdges = branchEdges.Count(static edge => string.IsNullOrEmpty(edge.Condition));
                if (defaultEdges > 1)
                {
                    context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                        "分支门最多只能有一条无条件默认边"));
                }

                foreach (var edge in branchEdges)
                {
                    if (string.IsNullOrEmpty(edge.Condition))
                    {
                        continue;
                    }

                    if (node.Type == AiNodeTypes.Condition)
                    {
                        ValidateCondition(context, edge.Condition, node.NodeId, $"edges[{edge.From}->{edge.To}]",
                            AiCompileRuleSupport.WithInputMapRoots(node, context.AllowedRoots));
                    }
                    else
                    {
                        ValidateGateCondition(context, node, edge, $"edges[{edge.From}->{edge.To}]");
                    }
                }

                continue;
            }

            foreach (var edge in branchEdges)
            {
                context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.BranchGateInvalid,
                    $"只有分支门（Condition/Switch/Categorize/Scored）可以声明 branch 出边，{node.Type} 节点非法"));
            }
        }
    }

    private static void ValidateGateCondition(CompileContext context, AiCompiledNode node, AiCompiledEdge edge, string field)
    {
        var valid = node.Type switch
        {
            AiNodeTypes.Switch => AiGateConditions.TryParseEquality(edge.Condition, out _),
            AiNodeTypes.Categorize => AiGateConditions.TryParseKeyword(edge.Condition, out _),
            AiNodeTypes.Scored => AiGateConditions.TryParseBand(edge.Condition, out _, out _),
            _ => true
        };

        if (!valid)
        {
            context.Issues.Add(context.Issue(node.NodeId, field, AiWorkflowCompileCodes.GateConditionSyntax,
                $"{node.Type} 条件语法非法：{edge.Condition}"));
        }
    }

    private static void ValidateCondition(CompileContext context, string condition, string nodeId, string field,
        IReadOnlySet<string> allowedRoots)
    {
        var parser = new AiExpressionParser(condition, AiWorkflowCompileCodes.ConditionSyntax);
        AiExpressionNode parsed;
        try
        {
            parsed = parser.Parse();
        }
        catch (AiExpressionException exception)
        {
            context.Issues.Add(context.Issue(nodeId, field, exception.Code, exception.Message));
            return;
        }

        var (roots, functions) = AiExpressionEvaluator.CollectReferences(parsed);
        foreach (var function in functions)
        {
            if (!AiExpressionFunctions.Names.Contains(function, StringComparer.OrdinalIgnoreCase))
            {
                context.Issues.Add(context.Issue(nodeId, field, AiWorkflowCompileCodes.ConditionReferenceUnknown,
                    $"条件引用了未声明的只读函数：{function}"));
            }
        }

        foreach (var root in roots)
        {
            if (!allowedRoots.Contains(root))
            {
                context.Issues.Add(context.Issue(nodeId, field, AiWorkflowCompileCodes.ConditionReferenceUnknown,
                    $"条件引用了未知变量或节点输出：{root}"));
            }
        }
    }
}
