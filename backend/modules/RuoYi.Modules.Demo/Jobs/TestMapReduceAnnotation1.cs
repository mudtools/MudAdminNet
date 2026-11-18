using RuoYi.Api.Contracts.Scheduling;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// MapReduce 任务（对应源端 TestMapReduceAnnotation1，@JobExecutor(name = "testMapReduceAnnotation1")）：
/// 与 testMapJobAnnotation 相同的 Map 阶段（1..200 → 4 片并行求和），额外执行 Reduce 阶段：
/// 汇总全部 partitionTotal（= sum(1275, 3775, 6275, 8775) = 20100）。
/// </summary>
[JobExecutor("testMapReduceAnnotation1", Group = "ruoyi", Description = "MapReduce任务（分片并行累加后汇总）")]
public sealed class TestMapReduceAnnotation1(
    ILogger<TestMapReduceAnnotation1> logger,
    IJobRetryPolicy retryPolicy,
    IMapReduceExecutor mapReduceExecutor) : RuoYiJob(logger, retryPolicy)
{
    private const int PartitionSize = 50;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var partitions = Enumerable.Range(1, 200).Chunk(PartitionSize).ToList();

        Logger.LogInformation("完成分配任务：{PartitionCount} 个分片", partitions.Count);
        return await mapReduceExecutor.ExecuteAsync(
            partitions,
            async (partition, token) =>
            {
                var partitionTotal = partition.Sum();
                await Task.Delay(TimeSpan.FromSeconds(3), token); // 源端 ThreadUtil.sleep(3, SECONDS) 模拟分片计算
                Logger.LogInformation("partitionTotal: {PartitionTotal}", partitionTotal);
                return partitionTotal;
            },
            (results, token) =>
            {
                var reduceTotal = results.Sum();
                Logger.LogInformation("reduceTotal: {ReduceTotal}", reduceTotal);
                return Task.FromResult<object>(reduceTotal);
            },
            mapParallelism: 4,
            ct);
    }
}