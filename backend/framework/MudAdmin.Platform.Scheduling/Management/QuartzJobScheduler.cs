namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 基于 Quartz IScheduler 的调度管理实现（触发器/暂停/恢复/枚举）。
/// 身份约定（docs/需求说明-01-系统基础设施.md）：JobKey.Name = 执行器名，Group = 配置分组；
/// 手动触发与列表按执行器名寻址，另对旧注册语义（JobKey.Name=配置名）做 JobDataMap 兜底扫描。
/// </summary>
public sealed class QuartzJobScheduler(
    ISchedulerFactory schedulerFactory,
    IJobExecutorRegistry registry,
    IOptions<SchedulingOptions> options) : IJobScheduler
{
    /// <summary>管理面可写：共享 AdoJobStore，或本宿主就是执行端（RAM 模式下单机自洽）</summary>
    public bool Manageable => options.Value.UseAdoStore || !options.Value.ManageOnly;

    public async Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default)
    {
        var descriptor = registry.Resolve(executorName)
                          ?? throw new KeyNotFoundException($"执行器不存在：{executorName}");
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var jobKey = await ResolveJobKeyAsync(scheduler, descriptor, ct);

        // 只覆盖本次显式提供的键：未传的参数沿用 JobDetail 的持久默认值（MergedJobDataMap 语义）；
        // 重试参数由 JobDetail 承载，手动触发不再写死覆盖，避免绕过配置/特性声明的重试策略。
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
    /// 按 JobKey + 分组触发（自定义定时任务寻址）：校验任务存在后只叠加本次显式提供的参数/上下文，
    /// 未传的键沿用 JobDetail 持久值（executorName 缺省回退 JobKey.Name）。
    /// </summary>
    public async Task TriggerByKeyAsync(string jobKey, string group, string? jobParams = null,
        string? wfContext = null, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        await TriggerByKeyOnSchedulerAsync(scheduler, new JobKey(jobKey, group), jobParams, wfContext, ct);
    }

    public async Task PauseAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task PauseJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var key = new JobKey(name, group);
        await EnsureJobExistsAsync(scheduler, key, ct);
        await scheduler.PauseJob(key, ct);
    }

    public async Task ResumeJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var key = new JobKey(name, group);
        await EnsureJobExistsAsync(scheduler, key, ct);
        await scheduler.ResumeJob(key, ct);
    }

    private static async Task EnsureJobExistsAsync(IScheduler scheduler, JobKey key, CancellationToken ct)
    {
        if (!await scheduler.Exists(key, ct))
        {
            throw new KeyNotFoundException(
                $"调度器中没有任务 {key.Name}（分组 {key.Group}），请确认执行端（JobWorker）已启动并完成注册");
        }
    }

    public async Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        return await ReadSchedulerAsync(scheduler, ct);
    }

    /// <summary>
    /// 把单个调度器的 JobDetail + Trigger 投影为统一任务视图。
    /// 本端单调度器与管理端聚合调度器（跨两套 SchedulerName/表前缀）共用同一套投影口径。
    /// </summary>
    internal static async Task<List<JobScheduleItem>> ReadSchedulerAsync(IScheduler scheduler, CancellationToken ct = default)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var items = new List<JobScheduleItem>(keys.Count);

        foreach (var key in keys)
        {
            var detail = await scheduler.GetJobDetail(key, ct);
            if (detail is null)
            {
                continue;
            }

            var executorName = detail.JobDataMap.GetString(MudAdminJob.ExecutorNameKey) ?? key.Name;
            var triggers = await scheduler.GetTriggersOfJob(key, ct);

            string triggerType = "manual";
            string? cron = null;
            int? intervalSeconds = null;
            DateTimeOffset? nextFireTime = null;
            var scheduledCount = 0;
            var pausedCount = 0;
            var blockedCount = 0;
            var completeCount = 0;
            var hasErrorTrigger = false;

            foreach (var trigger in triggers)
            {
                // 手动触发（MT_*，默认组）只代表一次执行，不属于调度计划：
                // 否则会被投影成"固定间隔 0s"，且让任务永远显示为"有触发器"
                if (IsManualTrigger(trigger))
                {
                    continue;
                }

                scheduledCount++;
                if (trigger is ICronTrigger { CronExpressionString: { } expression })
                {
                    triggerType = "cron";
                    cron = expression;
                    intervalSeconds = null;
                }
                else if (trigger is ISimpleTrigger simple && !string.Equals(triggerType, "cron", StringComparison.Ordinal))
                {
                    triggerType = "interval";
                    intervalSeconds = (int)Math.Round(simple.RepeatInterval.TotalSeconds);
                }
                else if (string.Equals(triggerType, "manual", StringComparison.Ordinal))
                {
                    // 其它触发器（日历/日间）按固定间隔口径展示
                    triggerType = "interval";
                }

                if (trigger.NextFireTimeUtc is { } fireTime && (nextFireTime is null || fireTime < nextFireTime))
                {
                    nextFireTime = fireTime;
                }

                var state = await scheduler.GetTriggerState(trigger.Key, ct);
                if (state == TriggerState.Paused)
                {
                    pausedCount++;
                }

                if (state == TriggerState.Error)
                {
                    hasErrorTrigger = true;
                }

                if (state == TriggerState.Blocked)
                {
                    blockedCount++;
                }

                if (state == TriggerState.Complete)
                {
                    completeCount++;
                }
            }

            // 分组暂停与逐触发器暂停都算"已暂停"；无触发器任务只可能被分组整体暂停
            var paused = await scheduler.IsJobGroupPaused(key.Group, ct)
                         || (scheduledCount > 0 && pausedCount == scheduledCount);
            var triggerState = ResolveTriggerState(scheduledCount, pausedCount, hasErrorTrigger,
                blockedCount, completeCount);

            items.Add(new JobScheduleItem(key.Name, key.Group, executorName, detail.Description,
                triggerType, cron, intervalSeconds, nextFireTime, paused,
                detail.JobDataMap.GetString(MudAdminJob.JobParamsKey),
                GetInt(detail.JobDataMap, MudAdminJob.MaxRetryTimesKey, JobRetryDefaults.MaxRetryTimes),
                GetInt(detail.JobDataMap, MudAdminJob.RetryIntervalKey, JobRetryDefaults.RetryInterval),
                detail.JobDataMap.GetString(MudAdminJob.DisplayNameKey),
                triggerState));
        }

        return items;
    }

    /// <summary>
    /// 多触发器归并为单一展示态：任一 ERROR 优先，其次全暂停、任一 BLOCKED、全完成，最后 NORMAL；无触发器为 null。
    /// </summary>
    internal static string? ResolveTriggerState(int scheduledCount, int pausedCount, bool hasErrorTrigger,
        int blockedCount = 0, int completeCount = 0)
        => scheduledCount == 0
            ? null
            : hasErrorTrigger
                ? "ERROR"
                : pausedCount == scheduledCount
                    ? "PAUSED"
                    : blockedCount > 0
                        ? "BLOCKED"
                        : completeCount == scheduledCount ? "COMPLETE" : "NORMAL";

    /// <summary>读取 JobDataMap 中的非负整数（AdoJobStore 以字符串存储；脏值回退缺省值）</summary>
    internal static int GetInt(JobDataMap map, string key, int fallback)
        => int.TryParse(map.GetString(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
           && parsed >= 0
            ? parsed
            : fallback;

    /// <summary>Quartz 手动触发：键名 MT_* 且位于默认组，并带 SchedulerConstants.ManualTrigger 标记</summary>
    internal static bool IsManualTrigger(ITrigger trigger)
        => string.Equals(trigger.JobDataMap.GetString(SchedulerConstants.ManualTrigger), "true",
               StringComparison.OrdinalIgnoreCase)
           || (trigger.Key.Group == TriggerKey.DefaultGroup
               && trigger.Key.Name.StartsWith("MT_", StringComparison.Ordinal));

    /// <summary>
    /// 在指定调度器上按 JobKey 触发：任务不存在抛 KeyNotFoundException（提示执行端未注册），
    /// 只叠加显式提供的参数/上下文键。聚合调度器与单调度器共用同一份实现。
    /// </summary>
    internal static async Task TriggerByKeyOnSchedulerAsync(IScheduler scheduler, JobKey key,
        string? jobParams, string? wfContext, CancellationToken ct)
    {
        var detail = await scheduler.GetJobDetail(key, ct);
        if (detail is null)
        {
            throw new KeyNotFoundException(
                $"调度器中没有任务 {key.Name}（分组 {key.Group}），请确认执行端已启动并完成同步");
        }

        // MergedJobDataMap 语义：TriggerJob 传入的键优先，未传的键沿用 JobDetail 持久值
        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = detail.JobDataMap.GetString(MudAdminJob.ExecutorNameKey) ?? key.Name
        };
        if (jobParams is not null)
        {
            data[MudAdminJob.JobParamsKey] = jobParams;
        }

        if (wfContext is not null)
        {
            data[MudAdminJob.WfContextKey] = wfContext;
        }

        await scheduler.TriggerJob(key, data, ct);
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
            $"执行器 {descriptor.Name} 尚未注册到调度器，请确认执行端（JobWorker）已启动并完成注册");
    }
}