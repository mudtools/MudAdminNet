using RuoYi.Api.Contracts.Scheduling;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// Map 任务（对应源端 TestMapJobAnnotation，@JobExecutor(name = "testMapJobAnnotation")）：
/// 源端把 1..200 按 partitionSize=50 拆成 4 片，MapHandler.doMap 分发给客户端执行 doCalc（每片求和，休眠 3s）。
/// 本实现以 IMapReduceExecutor 承载"拆分 + 并行 Map"语义（只分片不关注汇总结果，与源端一致）。
/// </summary>
[JobExecutor("testMapJobAnnotation", Group = "ruoyi", Description = "Map任务（1..200 每 50 一片并行累加）")]
public sealed class TestMapJobAnnotation(
    ILogger<TestMapJobAnnotation> logger,
    IJobRetryPolicy retryPolicy,
    IMapReduceExecutor mapReduceExecutor) : RuoYiJob(logger, retryPolicy)
{
    private const int PartitionSize = 50;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        // 源端 IntStream.rangeClosed(1, 200) 且 (i-1)/50 分片；C# 侧用 Chunk 等价切分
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
            (results, token) => Task.FromResult<object>(results.Sum()),
            mapParallelism: 4,
            ct);
    }
}