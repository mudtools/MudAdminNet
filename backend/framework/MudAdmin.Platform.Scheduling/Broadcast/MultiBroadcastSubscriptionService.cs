using MudAdmin.Platform.Scheduling.Management;

namespace MudAdmin.Platform.Scheduling.Broadcast;

/// <summary>
/// 合并执行端的广播接收端：订阅一次，按执行器名解析归属切片调度器后触发（避免把 A 切片执行器误触发到 B 调度器）。
/// </summary>
internal sealed partial class MultiBroadcastSubscriptionService : IHostedService
{
    private readonly IBroadcastRouter _router;
    private readonly IJobExecutorRegistry _registry;
    private readonly SchedulerLocator _locator;
    private readonly ILogger<MultiBroadcastSubscriptionService> _logger;
    private IDisposable? _subscription;

    public MultiBroadcastSubscriptionService(IBroadcastRouter router, IJobExecutorRegistry registry,
        IServiceProvider services, IReadOnlyList<string> schedulerNames,
        ILogger<MultiBroadcastSubscriptionService> logger)
    {
        _router = router;
        _registry = registry;
        _logger = logger;
        _locator = new SchedulerLocator(services, schedulerNames);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = _router.Subscribe(HandleAsync);
        Log.LogSubscribed(_logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    private async Task HandleAsync(BroadcastMessage message, CancellationToken ct)
    {
        var descriptor = _registry.Resolve(message.ExecutorName);
        if (descriptor is null)
        {
            Log.LogUnknownExecutor(_logger, message.ExecutorName);
            return;
        }

        var target = await _locator.FindByExecutorNameAsync(descriptor.Name, ct);
        if (target is null)
        {
            Log.LogUnknownExecutor(_logger, message.ExecutorName);
            return;
        }

        var data = BroadcastJobData.Build(descriptor, message);

        await target.Value.Scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
        Log.LogDelivered(_logger, descriptor.Name);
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
