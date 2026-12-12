using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// 进程内 MapReduce 实现：Task 并行 map（上限 mapParallelism）+ reduce 汇总。
/// 源端 SnailJob 的"跨实例动态分片"由服务端 + 广播配合完成，本实现承载单分片计算语义。
/// </summary>
public sealed class InProcessMapReduceExecutor : IMapReduceExecutor
{
    public async Task<JobExecutionResult> ExecuteAsync<TIn, TOut>(
        IReadOnlyList<TIn> source,
        Func<TIn, CancellationToken, Task<TOut>> map,
        Func<IReadOnlyList<TOut>, CancellationToken, Task<object>> reduce,
        int mapParallelism,
        CancellationToken ct)
    {
        if (source.Count == 0)
        {
            return JobExecutionResult.Success("空数据集，无需计算");
        }

        using var semaphore = new SemaphoreSlim(Math.Max(1, mapParallelism));
        var results = new TOut[source.Count];
        var tasks = source.Select(async (item, index) =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                results[index] = await map(item, ct);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
        var reduced = await reduce(results, ct);
        return JobExecutionResult.Success($"MapReduce 完成：map={source.Count}，结果={reduced}");
    }
}