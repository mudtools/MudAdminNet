using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 作用域规则：parentId 合法性、宏嵌套禁止、跨作用域边禁止、子图结构（唯一入口/出口/入口可达）与 Loop 终止条件。
/// </summary>
internal sealed class ScopeRule(IOptionsMonitor<AiOrchestrationOptions> orchestrationOptions) : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        foreach (var node in context.Nodes.Values)
        {
            if (node.ParentId is null)
            {
                continue;
            }

            if (!context.Nodes.TryGetValue(node.ParentId, out var parent)
                || !AiCompileRuleSupport.MacroTypes.Contains(parent.Type))
            {
                context.Issues.Add(context.Issue(node.NodeId, "parentId", AiWorkflowCompileCodes.MacroParentUnknown,
                    $"parentId 指向的节点不存在或不是子图宏：{node.ParentId}"));
                continue;
            }

            if (AiCompileRuleSupport.MacroTypes.Contains(node.Type))
            {
                context.Issues.Add(context.Issue(node.NodeId, "parentId", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "子图宏不得嵌套：宏节点的 parentId 必须为空"));
            }

            if (node.Type == AiNodeTypes.Begin)
            {
                context.Issues.Add(context.Issue(node.NodeId, "type", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "Begin 是顶层入口，不得作为子图成员"));
            }
        }

        foreach (var edge in context.Edges)
        {
            var fromScope = context.Nodes[edge.From].ParentId;
            var toScope = context.Nodes[edge.To].ParentId;
            if (!string.Equals(fromScope, toScope, StringComparison.Ordinal))
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                    $"边跨越作用域（{fromScope ?? "root"} → {toScope ?? "root"}）：{edge.From} → {edge.To}"));
            }
        }

        foreach (var macro in context.Nodes.Values.Where(static node => AiCompileRuleSupport.MacroTypes.Contains(node.Type)))
        {
            ValidateMacroStructure(context, macro);
        }
    }

    private void ValidateMacroStructure(CompileContext context, AiCompiledNode macro)
    {
        var nodes = context.Nodes;
        var edges = context.Edges;
        var children = nodes.Values.Where(node => string.Equals(node.ParentId, macro.NodeId, StringComparison.Ordinal))
            .ToList();
        if (children.Count == 0)
        {
            context.Issues.Add(context.Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图宏至少需要一个子节点（经 parentId 归属）"));
            return;
        }

        var childIds = children.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        var innerEdges = edges.Where(edge => childIds.Contains(edge.From) && childIds.Contains(edge.To)).ToList();

        if (innerEdges.Any(static edge => edge.Kind is AiEdgeKinds.FanOut or AiEdgeKinds.FanIn))
        {
            context.Issues.Add(context.Issue(macro.NodeId, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图内部不支持 fan_out/fan_in：宏本身已提供并发与迭代语义"));
        }

        foreach (var child in children)
        {
            if (child.Params is { ValueKind: JsonValueKind.Object } parameters
                && parameters.TryGetProperty("terminal", out var flag)
                && flag.ValueKind == JsonValueKind.True)
            {
                context.Issues.Add(context.Issue(child.NodeId, "params.terminal", AiWorkflowCompileCodes.MacroScopeInvalid,
                    "子图内节点不得声明 terminal=true（终态语义只属于顶层图）"));
            }
        }

        var entries = children.Where(child => !innerEdges.Any(edge => edge.To == child.NodeId)).ToList();
        if (entries.Count != 1)
        {
            context.Issues.Add(context.Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                $"子图必须有且仅有一个入口（无入边的子节点），当前 {entries.Count} 个"));
            return;
        }

        if (!innerEdges.Any(edge => edge.From == entries[0].NodeId))
        {
            context.Issues.Add(context.Issue(entries[0].NodeId, "edges", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图入口没有任何出边，子图无法推进"));
        }

        var exits = children.Where(child => !innerEdges.Any(edge => edge.From == child.NodeId)).ToList();
        if (exits.Count == 0)
        {
            context.Issues.Add(context.Issue(macro.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                "子图必须至少有一个出口（无出边的子节点）"));
        }

        // 可达性判定统一走 GraphReachability（与顶层可达性同一实现）
        var reachable = GraphReachability.ReachableFrom(innerEdges, entries[0].NodeId);

        foreach (var child in children.Where(child => !reachable.Contains(child.NodeId)))
        {
            context.Issues.Add(context.Issue(child.NodeId, "nodes", AiWorkflowCompileCodes.MacroScopeInvalid,
                $"子图节点不可达（从入口 {entries[0].NodeId} 出发）：{child.NodeId}"));
        }

        if (macro.Type == AiNodeTypes.Loop)
        {
            ValidateLoopTermination(context, macro);
        }
    }

    private void ValidateLoopTermination(CompileContext context, AiCompiledNode macro)
    {
        var parameters = macro.Params is { ValueKind: JsonValueKind.Object } value ? value : (JsonElement?)null;
        var hasIterations = parameters?.TryGetProperty("iterations", out _) == true;
        var hasWhile = parameters?.TryGetProperty("while", out _) == true;
        var hasItems = parameters?.TryGetProperty("itemsTemplate", out _) == true;
        if (!hasIterations && !hasWhile && !hasItems)
        {
            context.Issues.Add(context.Issue(macro.NodeId, "params", AiWorkflowCompileCodes.MacroTerminationMissing,
                "Loop 缺少终止条件：iterations / while / itemsTemplate 至少声明其一"));
        }

        if (parameters?.TryGetProperty("maxIterations", out var max) == true
            && max.ValueKind == JsonValueKind.Number
            && max.TryGetInt32(out var limit)
            && limit > orchestrationOptions.CurrentValue.MaxLoopIterations)
        {
            context.Issues.Add(context.Issue(macro.NodeId, "params.maxIterations", AiWorkflowCompileCodes.NodeParamRange,
                $"maxIterations 不得超过部署上限 {orchestrationOptions.CurrentValue.MaxLoopIterations}"));
        }
    }
}
