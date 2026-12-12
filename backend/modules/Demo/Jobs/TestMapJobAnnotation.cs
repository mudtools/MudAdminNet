
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// Map 任务（对应源端 TestMapJobAnnotation，@JobExecutor(name = "testMapJobAnnotation")）：
/// 源端把 1..200 按 partitionSize=50 拆成 4 片，MapHandler.doMap 分发给客户端执行 doCalc（每片求和，休眠 3s）。
/// 本实现以 IMapReduceExecutor 承载"拆分 + 并行 Map"语义（只分片不关注汇总结果，与源端一致）。
/// </summary>
[JobExecutor("testMapJobAnnotation", Group = SchedulingConstants.DemoGroup, Description = "Map任务（1..200 每 50 一片并行累加）")]
public sealed partial class TestMapJobAnnotation(
    ILogger<TestMapJobAnnotation> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMapReduceExecutor mapReduceExecutor) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    private const int PartitionSize = 50;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        // 源端 IntStream.rangeClosed(1, 200) 且 (i-1)/50 分片；C# 侧用 Chunk 等价切分
        var partitions = Enumerable.Range(1, 200).Chunk(PartitionSize).ToList();

        Log.LogInformation1(Logger, partitions.Count);
        return await mapReduceExecutor.ExecuteAsync(
            partitions,
            async (partition, token) =>
            {
                var partitionTotal = partition.Sum();
                await Task.Delay(TimeSpan.FromSeconds(3), token); // 源端 ThreadUtil.sleep(3, SECONDS) 模拟分片计算
                Log.LogInformation2(Logger, partitionTotal);
                return partitionTotal;
            },
            (results, token) => Task.FromResult<object>(results.Sum()),
            mapParallelism: 4,
            ct);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "完成分配任务：{PartitionCount} 个分片")]
        public static partial void LogInformation1(ILogger logger, int partitionCount);

        [LoggerMessage(Level = LogLevel.Information, Message = "partitionTotal: {PartitionTotal}")]
        public static partial void LogInformation2(ILogger logger, int partitionTotal);

    }
}