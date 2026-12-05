using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// MapReduce 分片执行器（对应源端 testMapJobAnnotation / testMapReduceAnnotation1，docs/需求说明-01-系统基础设施.md）：
/// 自研拆分/并行计算/汇总；Map 阶段可跨实例（广播）或本实例并行，Reduce 阶段聚合结果。
/// </summary>
public interface IMapReduceExecutor
{
    /// <summary>
    /// 执行 MapReduce：把 <paramref name="source"/> 按 <paramref name="mapParallelism"/> 并行 map，
    /// 再用 <paramref name="reduce"/> 汇总全部 map 结果。
    /// </summary>
    Task<JobExecutionResult> ExecuteAsync<TIn, TOut>(
        IReadOnlyList<TIn> source,
        Func<TIn, CancellationToken, Task<TOut>> map,
        Func<IReadOnlyList<TOut>, CancellationToken, Task<object>> reduce,
        int mapParallelism,
        CancellationToken ct);
}