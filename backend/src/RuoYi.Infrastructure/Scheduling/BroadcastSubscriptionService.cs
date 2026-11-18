using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 广播任务投递服务（JobWorker 宿主使用；对应源端 SnailJob 服务端把广播任务分发给全部客户端）：
/// 订阅 <see cref="IBroadcastRouter"/> 的 fanout 消息，按 ExecutorName 找到本实例执行器，
/// 以 broadcastDelivered 标记触发本地调度器执行（避免再次触发广播造成死循环）。
/// 生产环境：IBroadcastRouter 为 RabbitMQ fanout 实现，本服务即每实例的执行接收端。
/// </summary>
public sealed class BroadcastSubscriptionService(
    IBroadcastRouter router,
    IJobExecutorRegistry registry,
    ISchedulerFactory schedulerFactory,
    ILogger<BroadcastSubscriptionService> logger) : IHostedService
{
    private IDisposable? _subscription;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = router.Subscribe(HandleAsync);
        logger.LogInformation("广播任务接收端已订阅（fanout）");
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
            logger.LogWarning("广播消息指向不存在的执行器：{Executor}", message.ExecutorName);
            return;
        }

        var scheduler = await schedulerFactory.GetScheduler(ct);
        var data = new JobDataMap
        {
            [RuoYiJob.ExecutorNameKey] = descriptor.Name,
            [RuoYiJob.JobParamsKey] = message.JobParams ?? string.Empty,
            [RuoYiJob.WfContextKey] = message.WfContext ?? string.Empty,
            [RuoYiJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture),
            [RuoYiJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture),
            [RuoYiJob.BroadcastDeliveredKey] = "true"
        };

        // 触发本实例的执行器（JobKey = 执行器名，与引导服务注册的 durable job 一致）
        await scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
        logger.LogInformation("已接收广播任务并触发本实例执行：{Executor}", descriptor.Name);
    }
}