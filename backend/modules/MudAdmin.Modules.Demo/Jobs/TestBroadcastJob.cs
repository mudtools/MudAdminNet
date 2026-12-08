using MudAdmin.Api.Contracts.Scheduling;

using Microsoft.Extensions.Logging;
using Quartz;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// 广播任务（对应源端 TestBroadcastJob，@JobExecutor(name = "testBroadcastJob")）。
/// 语义（docs/需求说明-01-系统基础设施.md）：Quartz 集群中 cron 触发器只在单实例执行，广播任务需 fanout 到全部实例。
/// - 根触发（broadcastDelivered=false）：经 IBroadcastRouter 分发后即返回，不重复执行本地工作；
/// - 广播投递（broadcastDelivered=true，由 BroadcastSubscriptionService 触发本实例执行）：执行实际工作。
/// 实际工作：随机 [0,100)，小于 50 抛失败（对齐源端 RandomUtil.randomInt(100) 模拟成败）。
/// </summary>
[JobExecutor("testBroadcastJob", Group = SchedulingConstants.DemoGroup, Description = "广播任务（fanout 触发全部实例）")]
public sealed partial class TestBroadcastJob(
    ILogger<TestBroadcastJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IBroadcastRouter broadcastRouter) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var data = context.MergedJobDataMap;
        var executorName = data.GetString(ExecutorNameKey) ?? "testBroadcastJob";

        if (!data.GetBoolean(BroadcastDeliveredKey))
        {
            // 根触发：分发到全部实例（含本实例），本实例工作由广播接收端触发执行
            await broadcastRouter.PublishAsync(
                new BroadcastMessage(executorName, data.GetString(JobParamsKey), data.GetString(WfContextKey)), ct);
            return JobExecutionResult.Success("广播任务已分发至全部实例");
        }

        // 本实例执行实际工作（对应源端 jobExecute）
        var randomInt = Random.Shared.Next(100);
        Log.LogInformation1(Logger, randomInt);
        if (randomInt < 50)
        {
            return JobExecutionResult.Failure("随机数小于50，收集日志任务执行失败");
        }

        return JobExecutionResult.Success("随机数大于50，收集日志任务执行成功");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "随机数: {RandomInt}")]
        public static partial void LogInformation1(ILogger logger, int randomInt);

    }
}