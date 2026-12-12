
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// MapReduce 任务（对应源端 TestMapReduceAnnotation1，@JobExecutor(name = "testMapReduceAnnotation1")）：
/// 与 testMapJobAnnotation 相同的 Map 阶段（1..200 → 4 片并行求和），额外执行 Reduce 阶段：
/// 汇总全部 partitionTotal（= sum(1275, 3775, 6275, 8775) = 20100）。
/// </summary>
[JobExecutor("testMapReduceAnnotation1", Group = SchedulingConstants.DemoGroup, Description = "MapReduce任务（分片并行累加后汇总）")]
public sealed partial class TestMapReduceAnnotation1(
    ILogger<TestMapReduceAnnotation1> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMapReduceExecutor mapReduceExecutor) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    private const int PartitionSize = 50;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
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
            (results, token) =>
            {
                var reduceTotal = results.Sum();
                Log.LogInformation3(Logger, reduceTotal);
                return Task.FromResult<object>(reduceTotal);
            },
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

        [LoggerMessage(Level = LogLevel.Information, Message = "reduceTotal: {ReduceTotal}")]
        public static partial void LogInformation3(ILogger logger, int reduceTotal);

    }
}