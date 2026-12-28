using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 拓扑规则：唯一 Begin 与无入边、顶层可达性（统一走 <see cref="GraphReachability"/>）、
/// 按作用域分层环检测、终态存在性与 terminal 声明一致性、fan_out/fan_in 配对。
/// </summary>
internal sealed class TopologyRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        var nodes = context.Nodes;
        var edges = context.Edges;

        ValidateBegin(context);
        ValidateReachabilityAndCycles(context);
        ValidateTerminals(context);
        ValidateFanPairing(context);
    }

    private static void ValidateBegin(CompileContext context)
    {
        var nodes = context.Nodes;
        var begins = nodes.Values.Where(static node => node.Type == AiNodeTypes.Begin
                                                    && node.ParentId is null).ToArray();
        if (begins.Length == 0)
        {
            context.Issues.Add(context.Issue(string.Empty, "nodes", AiWorkflowCompileCodes.BeginMissing, "编排图缺少唯一 Begin 节点"));
            return;
        }

        if (begins.Length > 1)
        {
            context.Issues.Add(context.Issue(begins[1].NodeId, "type", AiWorkflowCompileCodes.BeginMissing,
                $"编排图存在多个 Begin 节点：{string.Join(", ", begins.Select(static node => node.NodeId))}"));
        }

        foreach (var edge in context.Edges.Where(edge => nodes.TryGetValue(edge.To, out var node)
                     && node.Type == AiNodeTypes.Begin))
        {
            context.Issues.Add(context.Issue(edge.To, "edges", AiWorkflowCompileCodes.BeginHasIncoming,
                $"Begin 节点不得存在入边：{edge.From} → {edge.To}"));
        }
    }

    private static void ValidateReachabilityAndCycles(CompileContext context)
    {
        var nodes = context.Nodes;
        var begin = nodes.Values.FirstOrDefault(static node => node.Type == AiNodeTypes.Begin
                                                            && node.ParentId is null);
        if (begin is not null)
        {
            // 与子图入口可达性共用同一实现，仅以「落点为顶层节点」过滤遍历范围
            var reachable = GraphReachability.ReachableFrom(context.Edges, begin.NodeId,
                edge => nodes[edge.To].ParentId is null);

            foreach (var node in nodes.Values.Where(node => node.ParentId is null
                                                          && !reachable.Contains(node.NodeId)))
            {
                context.Issues.Add(context.Issue(node.NodeId, "nodes", AiWorkflowCompileCodes.NodeUnreachable,
                    $"节点不可达：{node.NodeId}"));
            }
        }

        // Kahn 拓扑排序按作用域分别检测：顶层图与每个子图都必须是 DAG；
        // Loop 的「回路」由宏的迭代语义承载，而不是靠图上的环。
        foreach (var scope in nodes.Values.Select(static node => node.ParentId).Distinct(StringComparer.Ordinal))
        {
            var members = nodes.Values.Where(node => string.Equals(node.ParentId, scope, StringComparison.Ordinal))
                .ToList();
            if (members.Count == 0)
            {
                continue;
            }

            var memberIds = members.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
            var innerEdges = context.Edges.Where(edge => memberIds.Contains(edge.From) && memberIds.Contains(edge.To))
                .ToList();
            var indegree = members.ToDictionary(static node => node.NodeId, _ => 0, StringComparer.Ordinal);
            foreach (var edge in innerEdges)
            {
                indegree[edge.To]++;
            }

            var pending = new Queue<string>(members.Select(static node => node.NodeId).Where(id => indegree[id] == 0));
            var visited = 0;
            while (pending.Count > 0)
            {
                var current = pending.Dequeue();
                visited++;
                foreach (var edge in innerEdges.Where(edge => edge.From == current))
                {
                    indegree[edge.To]--;
                    if (indegree[edge.To] == 0)
                    {
                        pending.Enqueue(edge.To);
                    }
                }
            }

            if (visited < members.Count)
            {
                var cyclic = members.Select(static node => node.NodeId).First(id => indegree[id] > 0);
                var scopeName = scope is null ? "顶层图" : $"子图 {scope}";
                context.Issues.Add(context.Issue(cyclic, "edges", AiWorkflowCompileCodes.GraphCycle,
                    $"{scopeName}存在静态环：Loop 的有界迭代不得依赖图上的环"));
            }
        }
    }

    private static void ValidateTerminals(CompileContext context)
    {
        var nodes = context.Nodes;
        var rootNodes = nodes.Values.Where(static node => node.ParentId is null).ToList();
        var rootIds = rootNodes.Select(static node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        if (rootNodes.Count > 0 && rootNodes.All(node => context.Edges.Any(edge => edge.From == node.NodeId
                                                                        && rootIds.Contains(edge.To))))
        {
            context.Issues.Add(context.Issue(string.Empty, "nodes", AiWorkflowCompileCodes.TerminalMissing,
                "编排图没有任何终态节点（顶层所有节点都有出边）"));
        }

        foreach (var node in nodes.Values)
        {
            var declaresTerminal = node.Params is { ValueKind: System.Text.Json.JsonValueKind.Object } parameters
                                   && parameters.TryGetProperty("terminal", out var flag)
                                   && flag.ValueKind is System.Text.Json.JsonValueKind.True;
            if (!declaresTerminal)
            {
                continue;
            }

            if (context.Edges.Any(edge => edge.From == node.NodeId))
            {
                context.Issues.Add(context.Issue(node.NodeId, "params.terminal", AiWorkflowCompileCodes.TerminalHasOutgoing,
                    $"节点声明 terminal=true 但仍存在出边：{node.NodeId}"));
            }
        }
    }

    private static void ValidateFanPairing(CompileContext context)
    {
        var edges = context.Edges;
        var outgoingBySource = edges.GroupBy(static edge => edge.From, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.ToList(), StringComparer.Ordinal);
        var incomingByTarget = edges.GroupBy(static edge => edge.To, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.ToList(), StringComparer.Ordinal);

        foreach (var edge in edges)
        {
            if (edge.Kind == AiEdgeKinds.FanIn)
            {
                // fan_in 的起点必须是 fan_out 的落点，两者在同一段并行分支上闭环
                var sourceHasFanOut = incomingByTarget.TryGetValue(edge.From, out var sourceIn)
                                      && sourceIn.Any(static candidate => candidate.Kind == AiEdgeKinds.FanOut);
                if (!sourceHasFanOut)
                {
                    context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.FanInUnpaired,
                        $"fan_in 边缺少配对的 fan_out 来源：{edge.From} → {edge.To}"));
                }
            }

            if (edge.Kind != AiEdgeKinds.FanOut)
            {
                continue;
            }

            // 配对口径：fan_out 的落点必须以 fan_in 边收尾（分支汇入屏障），否则视为未配对
            var targetHasFanIn = outgoingBySource.TryGetValue(edge.To, out var targetOut)
                                  && targetOut.Any(static candidate => candidate.Kind == AiEdgeKinds.FanIn);
            if (!targetHasFanIn)
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.FanOutUnpaired,
                    $"fan_out 边缺少配对的 fan_in 汇合：{edge.From} → {edge.To}"));
            }

            if (outgoingBySource.TryGetValue(edge.From, out var fanOutSource)
                && fanOutSource.Count < 2)
            {
                context.Issues.Add(context.Issue(edge.From, "edges", AiWorkflowCompileCodes.FanOutUnpaired,
                    $"fan_out 源节点出边不足两条，无法构成并行扇出：{edge.From}"));
            }
        }
    }
}
