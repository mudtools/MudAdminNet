using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 输入绑定规则：多入边节点的 dataFrom/inputMap 声明完整性、来源一致性与别名合法性。
/// </summary>
internal sealed class InputBindingRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        foreach (var group in context.Edges.GroupBy(static edge => edge.To, StringComparer.Ordinal))
        {
            if (!context.Nodes.TryGetValue(group.Key, out var node) || group.Count() < 2)
            {
                continue;
            }

            var incoming = group.ToList();
            var declaredSources = incoming
                .Where(static edge => !string.IsNullOrEmpty(edge.DataFrom))
                .Select(static edge => edge.DataFrom!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var edge in incoming.Where(static edge => !string.IsNullOrEmpty(edge.DataFrom)))
            {
                if (!incoming.Any(candidate => string.Equals(candidate.From, edge.DataFrom, StringComparison.Ordinal)))
                {
                    context.Issues.Add(context.Issue(node.NodeId, "edges.dataFrom", AiWorkflowCompileCodes.DataFromUnknown,
                        $"dataFrom 指向的上游不在该节点入边集合中：{edge.DataFrom}"));
                }
            }

            var aliases = AiCompileRuleSupport.InputMapAliases(node);
            var hasInputMap = aliases.Count > 0;

            if (declaredSources.Length > 1)
            {
                context.Issues.Add(context.Issue(node.NodeId, "edges.dataFrom", AiWorkflowCompileCodes.DataFromConflict,
                    $"多条入边分别声明了不同 dataFrom，取值冲突：{string.Join(", ", declaredSources)}"));
                continue;
            }

            if (declaredSources.Length == 1 && hasInputMap)
            {
                context.Issues.Add(context.Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromConflict,
                    "同时声明了 dataFrom 与 inputMap，取值规则冲突"));
                continue;
            }

            if (declaredSources.Length == 0 && hasInputMap)
            {
                foreach (var (alias, upstream) in AiCompileRuleSupport.InputMapEntries(node))
                {
                    if (!AiCompileRuleSupport.NodeIdPattern.IsMatch(alias) || AiCompileRuleSupport.ReservedRoots.Contains(alias))
                    {
                        context.Issues.Add(context.Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromConflict,
                            $"inputMap 别名非法或与保留根冲突：{alias}"));
                        continue;
                    }

                    if (!incoming.Any(candidate => string.Equals(candidate.From, upstream, StringComparison.Ordinal)))
                    {
                        context.Issues.Add(context.Issue(node.NodeId, "params.inputMap", AiWorkflowCompileCodes.DataFromUnknown,
                            $"inputMap 指向的上游不在该节点入边集合中：{upstream}"));
                    }
                }

                continue;
            }

            if (declaredSources.Length == 0 && AiCompileRuleSupport.DataConsumingTypes.Contains(node.Type))
            {
                context.Issues.Add(context.Issue(node.NodeId, "edges", AiWorkflowCompileCodes.InputRuleMissing,
                    $"节点有 {incoming.Count} 条入边但未声明 dataFrom/inputMap，无法确定数据依赖"));
            }
        }
    }
}
