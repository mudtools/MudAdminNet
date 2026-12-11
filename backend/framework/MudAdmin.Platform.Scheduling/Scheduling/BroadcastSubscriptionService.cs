using System.Globalization;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 广播任务投递服务（JobWorker 宿主使用；对应源端 SnailJob 服务端把广播任务分发给全部客户端）：
/// 订阅 <see cref="IBroadcastRouter"/> 的 fanout 消息，按 ExecutorName 找到本实例执行器，
/// 以 broadcastDelivered 标记触发本地调度器执行（避免再次触发广播造成死循环）。
/// 生产环境：IBroadcastRouter 为 RabbitMQ fanout 实现，本服务即每实例的执行接收端。
/// </summary>
public sealed partial class BroadcastSubscriptionService(
    IBroadcastRouter router,
    IJobExecutorRegistry registry,
    ISchedulerFactory schedulerFactory,
    IOptions<SchedulingOptions> options,
    ILogger<BroadcastSubscriptionService> logger) : IHostedService
{
    private IDisposable? _subscription;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = router.Subscribe(HandleAsync);
        Log.LogInformation1(logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    private async Task HandleAsync(BroadcastMessage message, CancellationToken ct)
    {
        var descriptor = registry.Resolve(message.ExecutorName);
        if (descriptor is null)
        {
            Log.LogWarning2(logger, message.ExecutorName);
            return;
        }

        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = descriptor.Name,
            [MudAdminJob.JobParamsKey] = message.JobParams ?? string.Empty,
            [MudAdminJob.WfContextKey] = message.WfContext ?? string.Empty,
            [MudAdminJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture),
            [MudAdminJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture),
            [MudAdminJob.BroadcastDeliveredKey] = "true"
        };

        // 触发本实例的执行器（JobKey = 执行器名，与引导服务注册的 durable job 一致）
        await scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
        Log.LogInformation3(logger, descriptor.Name);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "广播任务接收端已订阅（fanout）")]
        public static partial void LogInformation1(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播消息指向不存在的执行器：{Executor}")]
        public static partial void LogWarning2(ILogger logger, string executor);

        [LoggerMessage(Level = LogLevel.Information, Message = "已接收广播任务并触发本实例执行：{Executor}")]
        public static partial void LogInformation3(ILogger logger, string executor);

    }
}