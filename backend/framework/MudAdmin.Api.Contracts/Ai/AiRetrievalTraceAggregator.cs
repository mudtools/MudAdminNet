namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 运行轨迹中的检索维度聚合（读模型 DTO 扩展，无表结构变更）：
/// 轮次只按 <see cref="AiRetrievalToolNames.SearchKnowledge"/> 计，精读/列举/大纲是检索工具调用但不计轮次。
/// <para>
/// 纯函数、无副作用：自动运行投递与轨迹读模型共用同一口径，避免「轮次」在两处各算一套。
/// </para>
/// </summary>
public static class AiRetrievalTraceAggregator
{
    /// <summary>检索轮次 = search_knowledge 调用次数；无轨迹返回 0。</summary>
    public static int CountRounds(IReadOnlyList<AiToolCallTrace>? traces)
    {
        if (traces is null || traces.Count == 0)
        {
            return 0;
        }

        var rounds = 0;
        foreach (var trace in traces)
        {
            if (string.Equals(trace.Name, AiRetrievalToolNames.SearchKnowledge, StringComparison.Ordinal))
            {
                rounds++;
            }
        }

        return rounds;
    }

    /// <summary>检索工具调用明细（含每次耗时摘要），保持调用顺序；无则空列表。</summary>
    public static IReadOnlyList<AiToolCallTrace> SelectCalls(IReadOnlyList<AiToolCallTrace>? traces)
    {
        if (traces is null || traces.Count == 0)
        {
            return [];
        }

        return traces
            .Where(trace => AiRetrievalToolNames.All.Contains(trace.Name))
            .ToList();
    }
}
