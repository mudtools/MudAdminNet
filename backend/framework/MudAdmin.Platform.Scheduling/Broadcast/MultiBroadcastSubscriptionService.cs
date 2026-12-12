namespace MudAdmin.Platform.Scheduling.Broadcast;

/// <summary>
/// 合并执行端的广播接收端：订阅一次，按执行器名解析归属切片调度器后触发（避免把 A 切片执行器误触发到 B 调度器）。
/// </summary>
internal sealed partial class MultiBroadcastSubscriptionService(
    IBroadcastRouter router,
    IJobExecutorRegistry registry,
    IServiceProvider services,
    IReadOnlyList<string> schedulerNames,
    ILogger<MultiBroadcastSubscriptionService> logger) : IHostedService
{
    private IDisposable? _subscription;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = router.Subscribe(HandleAsync);
        Log.LogSubscribed(logger);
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
            Log.LogUnknownExecutor(logger, message.ExecutorName);
            return;
        }

        var scheduler = await FindSchedulerAsync(descriptor.Name, ct);
        if (scheduler is null)
        {
            Log.LogUnknownExecutor(logger, message.ExecutorName);
            return;
        }

        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = descriptor.Name,
            [MudAdminJob.JobParamsKey] = message.JobParams ?? string.Empty,
            [MudAdminJob.WfContextKey] = message.WfContext ?? string.Empty,
            [MudAdminJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture),
            [MudAdminJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture),
            [MudAdminJob.BroadcastDeliveredKey] = "true"
        };

        await scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
        Log.LogDelivered(logger, descriptor.Name);
    }

    /// <summary>按执行器名找到持有该 JobDetail 的切片调度器（跨全部切片调度器逐个探测）</summary>
    private async Task<IScheduler?> FindSchedulerAsync(string executorName, CancellationToken ct)
    {
        foreach (var name in schedulerNames)
        {
            var factory = services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.LookupScheduler(name, ct);
            if (scheduler is null)
            {
                continue;
            }

            var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
            if (keys.Any(key => string.Equals(key.Name, executorName, StringComparison.OrdinalIgnoreCase)))
            {
                return scheduler;
            }
        }

        return null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "合并执行端广播接收端已订阅（按执行器名路由到所属切片调度器）")]
        public static partial void LogSubscribed(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播消息指向不存在或未注册的执行器：{Executor}")]
        public static partial void LogUnknownExecutor(ILogger logger, string executor);

        [LoggerMessage(Level = LogLevel.Information, Message = "已接收广播任务并触发对应切片执行：{Executor}")]
        public static partial void LogDelivered(ILogger logger, string executor);
    }
}