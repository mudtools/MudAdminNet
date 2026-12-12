namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 单个切片的启动引导：为指定具名调度器注册本切片的 JobDetail/Trigger 与 durable job（scope 限定到本切片执行器）。
/// 与 <see cref="JobSchedulerBootstrap"/> 复用同一份 <see cref="JobSchedulerBootstrap.ApplyTopologyAsync"/>。
/// </summary>
internal sealed partial class ProfileSchedulerBootstrap(
    IServiceProvider services,
    SchedulingOptions scheduling,
    IJobExecutorRegistry registry,
    DisplayOptions display,
    IReadOnlyCollection<string> scopeExecutorNames,
    IServiceScopeFactory scopeFactory,
    ILoggerFactory loggerFactory,
    ILogger<ProfileSchedulerBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var factory = services.GetRequiredKeyedService<ISchedulerFactory>(scheduling.SchedulerName);
        var scheduler = await factory.LookupScheduler(scheduling.SchedulerName, cancellationToken)
            ?? throw new InvalidOperationException($"未找到调度器 {scheduling.SchedulerName}：合并执行端装配未注册该切片");

        // misfire 落痕监听（每调度器各自一份）
        scheduler.ListenerManager.AddTriggerListener(
            new JobAuditTriggerListener(scopeFactory, loggerFactory.CreateLogger<JobAuditTriggerListener>()),
            [Matchers.AllTriggers()]);

        await JobSchedulerBootstrap.ApplyTopologyAsync(scheduler, registry, scheduling,
            manageOnly: scheduling.ManageOnly, display.Resolve(), logger, cancellationToken, scopeExecutorNames);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}