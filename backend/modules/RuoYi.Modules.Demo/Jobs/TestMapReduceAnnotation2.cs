using FreeSql;

using Microsoft.Extensions.Logging;

using Quartz;

using RuoYi.Infrastructure.Scheduling;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// MapReduce 任务 2（对应源端 TestMapReduceAnnotation2，@JobExecutor(name = "testMapReduceAnnotation2")）：
/// 与任务 1 的差异是"动态分片"——按每片 25 条切成 8 片、并行度 8；Map 同时产出每片的和与条数，
/// Reduce 汇总总量与总条数（200），用于验证分片数与并行度可配置。
/// </summary>
[JobExecutor("testMapReduceAnnotation2", Group = "ruoyi", Description = "MapReduce任务（动态分片 + 计数汇总）")]
public sealed class TestMapReduceAnnotation2(
    ILogger<TestMapReduceAnnotation2> logger,
    IJobRetryPolicy retryPolicy,
    IFreeSql fsql,
    IMapReduceExecutor mapReduceExecutor) : RuoYiJob(logger, retryPolicy, fsql)
{
    private const int PartitionSize = 25;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var partitions = Enumerable.Range(1, 200).Chunk(PartitionSize).ToList();
        Logger.LogInformation("完成分配任务：{PartitionCount} 个分片（每片 {PartitionSize} 条）",
            partitions.Count, PartitionSize);

        return await mapReduceExecutor.ExecuteAsync(
            partitions,
            (partition, token) =>
            {
                var sum = partition.Sum();
                Logger.LogInformation("partitionTotal: {PartitionTotal} / count: {PartitionCount}", sum,
                    partition.Length);
                return Task.FromResult((Sum: sum, Count: partition.Length));
            },
            (results, token) =>
            {
                var total = results.Sum(item => item.Sum);
                var count = results.Sum(item => item.Count);
                Logger.LogInformation("reduceTotal: {ReduceTotal} / reduceCount: {ReduceCount}", total, count);
                return Task.FromResult<object>(new { total, count });
            },
            mapParallelism: 8,
            ct);
    }
}
