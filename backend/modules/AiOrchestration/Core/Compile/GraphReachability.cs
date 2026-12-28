namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 有向图可达性单一实现：顶层 Begin 可达性与子图入口可达性共用，
/// 消除编译器内两处各自维护的 BFS 复制（口径漂移即校验漂移）。
/// </summary>
internal static class GraphReachability
{
    /// <summary>
    /// 从 <paramref name="start"/> 出发按有向边前进可达的全部节点；
    /// <paramref name="included"/> 用于把遍历限定在某个作用域（如仅顶层边或仅子图内部边）。
    /// </summary>
    public static HashSet<string> ReachableFrom(IEnumerable<AiCompiledEdge> edges, string start,
        Func<AiCompiledEdge, bool>? included = null)
    {
        var reachable = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in edges)
            {
                if (edge.From != current || (included is not null && !included(edge)))
                {
                    continue;
                }

                if (reachable.Add(edge.To))
                {
                    queue.Enqueue(edge.To);
                }
            }
        }

        return reachable;
    }
}
