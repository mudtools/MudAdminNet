namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 管理端调度器生命周期：创建并初始化全部具名调度器（主调度器 + 镜像），但**不启动**。
/// <para>
/// 管理端只做列表/触发/暂停等 RPC 操作；启动调度器会与执行端争抢到期触发器，造成同一任务双进程执行
/// （实测：Api 与 JobWorker 同时每 15s 执行 workflowTrigger）。Quartz 4.7.3 的
/// <c>AddQuartzHostedService(...AutoStart = false)</c> 在具名注册下不会阻止启动，故改为显式生命周期。
/// </para>
/// </summary>
internal sealed partial class ManageOnlySchedulerLifecycle(
    IServiceProvider services,
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> options,
    IEnumerable<SchedulerMirror> mirrors,
    ILogger<ManageOnlySchedulerLifecycle> logger) : IHostedService
{
    private readonly List<IScheduler> _schedulers = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var name in ResolveNames())
        {
            // GetScheduler 会创建并初始化调度器（含 AdoJobStore 表结构校验），但不触发任何触发器
            var factory = services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.GetScheduler(cancellationToken);
            _schedulers.Add(scheduler);
            var status = (await scheduler.GetStatus(cancellationToken)).ToString();
            Log.LogReady(logger, name, status);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var scheduler in _schedulers)
        {
            if (await scheduler.GetStatus(cancellationToken) != SchedulerStatus.Shutdown)
            {
                await scheduler.Shutdown(waitForJobsToComplete: true, cancellationToken);
            }
        }
    }

    /// <summary>主调度器 + 全部镜像调度器名（去重；镜像与主同名时只创建一次）</summary>
    private List<string> ResolveNames()
    {
        var names = new List<string> { options.Value.SchedulerName };
        foreach (var mirror in mirrors)
        {
            if (!names.Contains(mirror.Name, StringComparer.Ordinal))
            {
                names.Add(mirror.Name);
            }
        }

        return names;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "管理端调度器已创建（不启动）：{SchedulerName}，状态 {Status}")]
        public static partial void LogReady(ILogger logger, string schedulerName, string status);
    }
}