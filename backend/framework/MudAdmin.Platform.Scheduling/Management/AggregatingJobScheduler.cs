namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 跨多个具名调度器的聚合管理端口：列表/概览跨调度器合并，触发/暂停/恢复按执行器名路由到持有该任务的调度器。
/// 用于 Api 管理 JobWorker 与 AiWorker 两套物理隔离的调度器（docs/需求说明-01-系统基础设施.md）。
/// </summary>
public sealed class AggregatingJobScheduler : IJobScheduler
{
    private readonly IServiceProvider _services;
    private readonly IJobExecutorRegistry _registry;
    private readonly IReadOnlyList<string> _schedulerNames;
    private readonly bool _manageable;

    /// <summary>镜像调度器场景：主调度器（IOptions 默认名）+ 全部 SchedulerMirror。</summary>
    public AggregatingJobScheduler(IServiceProvider services, IJobExecutorRegistry registry,
        IOptions<SchedulingOptions> options, IEnumerable<SchedulerMirror> mirrors)
        : this(services, registry,
            [options.Value.SchedulerName, .. mirrors.Select(mirror => mirror.Name).Distinct(StringComparer.Ordinal)],
            options.Value.UseAdoStore || !options.Value.ManageOnly)
    {
    }

    /// <summary>合并执行端场景：直接给定全部调度器名（各切片的 SchedulerName）与可写性。</summary>
    public AggregatingJobScheduler(IServiceProvider services, IJobExecutorRegistry registry,
        IReadOnlyList<string> schedulerNames, bool manageable)
    {
        _services = services;
        _registry = registry;
        _schedulerNames = schedulerNames;
        _manageable = manageable;
    }

    /// <summary>管理面可写：共享 AdoJobStore，或本宿主就是执行端（RAM 模式下单机自洽）</summary>
    public bool Manageable => _manageable;

    public async Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default)
    {
        var descriptor = _registry.Resolve(executorName)
                          ?? throw new KeyNotFoundException($"执行器不存在：{executorName}");
        var (scheduler, _) = await ResolveForExecutorAsync(descriptor.Name, ct);
        var jobKey = await ResolveJobKeyAsync(scheduler, descriptor, ct);

        var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name };
        if (jobParams is not null)
        {
            data[MudAdminJob.JobParamsKey] = jobParams;
        }

        if (wfContext is not null)
        {
            data[MudAdminJob.WfContextKey] = wfContext;
        }

        await scheduler.TriggerJob(jobKey, data, ct);
    }

    /// <summary>
    /// 按 JobKey + 分组触发（自定义定时任务）：在聚合调度器中定位持有该任务的物理调度器后触发；
    /// 定位不到或重复持有都按错误处理，避免触发错任务。
    /// </summary>
    public async Task TriggerByKeyAsync(string jobKey, string group, string? jobParams = null,
        string? wfContext = null, CancellationToken ct = default)
    {
        var key = new JobKey(jobKey, group);
        var holders = new List<IScheduler>();
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            if (await scheduler.Exists(key, ct))
            {
                holders.Add(scheduler);
            }
        }

        if (holders.Count == 0)
        {
            throw new KeyNotFoundException(
                $"调度器中没有任务 {jobKey}（分组 {group}），请确认对应执行端已启动并完成同步");
        }

        if (holders.Count > 1)
        {
            throw new InvalidOperationException(
                $"任务 {jobKey}（分组 {group}）同时存在于多个调度器，拒绝触发以避免重复执行");
        }

        await QuartzJobScheduler.TriggerByKeyOnSchedulerAsync(holders[0], key, jobParams, wfContext, ct);
    }

    public async Task PauseAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
        }
    }

    public async Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
        }
    }

    public async Task PauseJobAsync(string name, string group, CancellationToken ct = default)
    {
        var (scheduler, _) = await ResolveForJobAsync(name, group, ct);
        await scheduler.PauseJob(new JobKey(name, group), ct);
    }

    public async Task ResumeJobAsync(string name, string group, CancellationToken ct = default)
    {
        var (scheduler, _) = await ResolveForJobAsync(name, group, ct);
        await scheduler.ResumeJob(new JobKey(name, group), ct);
    }

    public async Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default)
    {
        var items = new List<JobScheduleItem>();
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            items.AddRange(await QuartzJobScheduler.ReadSchedulerAsync(scheduler, ct));
        }

        // 同一执行器名理论上只属于一个执行端；防御式去重避免两个调度器出现同名任务时列表重复
        return items
            .GroupBy(item => $"{item.Name}\u001f{item.Group}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    private async Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> ResolveAllAsync(CancellationToken ct)
    {
        var result = new List<(IScheduler, string)>(_schedulerNames.Count);
        foreach (var name in _schedulerNames)
        {
            var factory = _services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.LookupScheduler(name, ct)
                           ?? throw new InvalidOperationException($"未找到调度器 {name}：本端 Quartz 未注册或名称不匹配");
            result.Add((scheduler, name));
        }

        return result;
    }

    /// <summary>按执行器名找到持有该 JobDetail 的调度器（跨两套调度器逐个探测）</summary>
    private async Task<(IScheduler Scheduler, string Name)> ResolveForExecutorAsync(string executorName,
        CancellationToken ct)
    {
        foreach (var (scheduler, name) in await ResolveAllAsync(ct))
        {
            var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
            if (keys.Any(key => string.Equals(key.Name, executorName, StringComparison.OrdinalIgnoreCase)))
            {
                return (scheduler, name);
            }
        }

        throw new KeyNotFoundException(
            $"执行器 {executorName} 尚未注册到任何调度器，请确认对应执行端已启动并完成注册");
    }

    private async Task<(IScheduler Scheduler, string Name)> ResolveForJobAsync(string name, string group,
        CancellationToken ct)
    {
        var key = new JobKey(name, group);
        foreach (var (scheduler, schedulerName) in await ResolveAllAsync(ct))
        {
            if (await scheduler.Exists(key, ct))
            {
                return (scheduler, schedulerName);
            }
        }

        throw new KeyNotFoundException(
            $"调度器中没有任务 {key.Name}（分组 {key.Group}），请确认对应执行端已启动并完成注册");
    }

    /// <summary>按执行器名解析 JobKey（JobKey.Name 即执行器名；跨分组取唯一同名任务）</summary>
    private static async Task<JobKey> ResolveJobKeyAsync(IScheduler scheduler, JobExecutorDescriptor descriptor,
        CancellationToken ct)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var byName = keys.FirstOrDefault(k => string.Equals(k.Name, descriptor.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        throw new KeyNotFoundException(
            $"执行器 {descriptor.Name} 尚未注册到调度器，请确认对应执行端已启动并完成注册");
    }
}