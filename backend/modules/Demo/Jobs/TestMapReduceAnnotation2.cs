
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// MapReduce 任务 2（对应源端 TestMapReduceAnnotation2，@JobExecutor(name = "testMapReduceAnnotation2")）：
/// 与任务 1 的差异是"动态分片"——按每片 25 条切成 8 片、并行度 8；Map 同时产出每片的和与条数，
/// Reduce 汇总总量与总条数（200），用于验证分片数与并行度可配置。
/// </summary>
[JobExecutor("testMapReduceAnnotation2", Group = SchedulingConstants.DemoGroup, Description = "MapReduce任务（动态分片 + 计数汇总）")]
public sealed partial class TestMapReduceAnnotation2(
    ILogger<TestMapReduceAnnotation2> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMapReduceExecutor mapReduceExecutor) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    private const int PartitionSize = 25;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var partitions = Enumerable.Range(1, 200).Chunk(PartitionSize).ToList();
        Log.LogInformation1(Logger, partitions.Count, PartitionSize);

        return await mapReduceExecutor.ExecuteAsync(
            partitions,
            (partition, token) =>
            {
                var sum = partition.Sum();
                Log.LogInformation2(Logger, sum, partition.Length);
                return Task.FromResult((Sum: sum, Count: partition.Length));
            },
            (results, token) =>
            {
                var total = results.Sum(item => item.Sum);
                var count = results.Sum(item => item.Count);
                Log.LogInformation3(Logger, total, count);
                return Task.FromResult<object>(new { total, count });
            },
            mapParallelism: 8,
            ct);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "完成分配任务：{PartitionCount} 个分片（每片 {PartitionSize} 条）")]
        public static partial void LogInformation1(ILogger logger, int partitionCount, int partitionSize);

        [LoggerMessage(Level = LogLevel.Information, Message = "partitionTotal: {PartitionTotal} / count: {PartitionCount}")]
        public static partial void LogInformation2(ILogger logger, int partitionTotal, int partitionCount);

        [LoggerMessage(Level = LogLevel.Information, Message = "reduceTotal: {ReduceTotal} / reduceCount: {ReduceCount}")]
        public static partial void LogInformation3(ILogger logger, int reduceTotal, int reduceCount);

    }
}
