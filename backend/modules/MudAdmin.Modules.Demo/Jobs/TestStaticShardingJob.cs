
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// 静态分片任务（对应源端 TestStaticShardingJob，@JobExecutor(name = "testStaticShardingJob")）。
/// jobParams 为 "from,to" 区间；按实例注册表把区间切成实例数份，本实例只处理自己的子区间
/// （对应源端 SnailJob 服务端静态分片 + 客户端只处理 assigned shard 的语义）。
/// </summary>
[JobExecutor("testStaticShardingJob", Group = SchedulingConstants.DemoGroup, Description = "静态分片任务（按实例数切分参数区间）")]
public sealed partial class TestStaticShardingJob(
    ILogger<TestStaticShardingJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IInstanceRegistry instanceRegistry,
    IOptions<SchedulingOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var jobParams = context.MergedJobDataMap.GetString(JobParamsKey) ?? string.Empty;
        var parts = jobParams.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2
            || !long.TryParse(parts[0], out var fromId)
            || !long.TryParse(parts[1], out var toId))
        {
            return JobExecutionResult.Failure($"jobParams 需为 \"from,to\" 区间格式，当前：{jobParams}");
        }

        if (fromId > toId)
        {
            return JobExecutionResult.Failure($"jobParams 区间非法：from({fromId}) &gt; to({toId})");
        }

        var activeInstances = await instanceRegistry.GetActiveInstancesAsync(ct);
        var ordered = activeInstances.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var instanceId = options.Value.InstanceId;
        var instanceIndex = Math.Max(0, ordered.IndexOf(instanceId));
        var (shardFrom, shardTo) = StaticSharding.ShardRange(fromId, toId, instanceIndex, ordered.Count);

        Log.LogInformation1(Logger, shardFrom, shardTo, instanceId, instanceIndex + 1, ordered.Count, fromId, toId);
        await Task.Delay(TimeSpan.FromSeconds(3), ct); // 模拟数据库加密处理耗时（源端 Thread.sleep(3000)）
        Log.LogInformation2(Logger, shardFrom, shardTo);

        return JobExecutionResult.Success($"执行分片任务完成（区间 {shardFrom}-{shardTo}）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "开始对id范围:{From}-{To}进行加密处理（实例 {Instance} = {Index}/{Count}，原始区间 {RawFrom}-{RawTo}）")]
        public static partial void LogInformation1(ILogger logger, long from, long to, string instance, int index, int count, long rawFrom, long rawTo);

        [LoggerMessage(Level = LogLevel.Information, Message = "对id范围:{From}-{To}进行加密处理完成")]
        public static partial void LogInformation2(ILogger logger, long from, long to);

    }
}