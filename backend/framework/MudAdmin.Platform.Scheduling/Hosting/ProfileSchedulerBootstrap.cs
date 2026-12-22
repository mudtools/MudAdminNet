namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 单个切片的启动引导：为指定具名调度器注册本切片的 JobDetail/Trigger 与 durable job（scope 限定到本切片执行器）。
/// 与 <see cref="JobSchedulerBootstrap"/> 复用同一份 <see cref="JobSchedulerBootstrap.ApplyTopologyAsync"/>。
/// </summary>
internal sealed partial class ProfileSchedulerBootstrap(
    IServiceProvider services,
    MudAdmin.SharedKernel.Options.SchedulingOptions scheduling,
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
        var scheduler = await JobSchedulerBootstrap.LookupSchedulerAsync(factory, scheduling.SchedulerName,
            $"未找到调度器 {scheduling.SchedulerName}：合并执行端装配未注册该切片", cancellationToken);

        // misfire 落痕监听（每调度器各自一份，查找与挂载逻辑与单端引导共用）
        JobSchedulerBootstrap.AttachMisfireAuditListener(scheduler, scopeFactory, loggerFactory);

        await JobSchedulerBootstrap.ApplyTopologyAsync(
            new TopologyContext(scheduler, registry, scheduling, display.Resolve(), logger, scopeExecutorNames),
            cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}