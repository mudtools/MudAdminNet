namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 拓扑写入上下文：把「调度器 + 注册表 + 调度配置 + Cron 时区 + 日志 + 执行器归属范围」收敛为一个对象，
/// 供系统任务引导与自定义任务收敛共用，避免两处各自拼装长参数列表时漏传或错位。
/// </summary>
internal sealed record TopologyContext(
    IScheduler Scheduler,
    IJobExecutorRegistry Registry,
    MudAdmin.SharedKernel.Options.SchedulingOptions Scheduling,
    TimeZoneInfo CronZone,
    ILogger Logger,
    IReadOnlyCollection<string>? ScopeExecutorNames);
