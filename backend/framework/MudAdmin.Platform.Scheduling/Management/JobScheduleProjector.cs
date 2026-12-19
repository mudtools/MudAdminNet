namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 任务视图投影的纯函数出口：把「触发器集合 + 调度状态 + 分组暂停」折算为 <see cref="JobScheduleItem"/>，
/// 与 Quartz 读取（GetJobKeys/GetJobDetail/GetTriggersOfJob/...）解耦，单测无需真实调度器即可覆盖六态。
/// </summary>
internal static class JobScheduleProjector
{
    public static JobScheduleItem Project(JobKey key, string? description, JobDataMap dataMap,
        IReadOnlyList<(ITrigger Trigger, TriggerState State)> triggers, bool groupPaused)
    {
        var aggregate = TriggerAggregate.Empty;
        foreach (var (trigger, state) in triggers)
        {
            // 手动触发（MT_*，默认组）只代表一次执行，不属于调度计划：
            // 否则会被投影成"固定间隔 0s"，且让任务永远显示为"有触发器"
            if (!QuartzJobScheduler.IsManualTrigger(trigger))
            {
                aggregate = aggregate.Apply(trigger, state);
            }
        }

        // 分组暂停与逐触发器暂停都算"已暂停"；无触发器任务只可能被分组整体暂停
        var paused = groupPaused
                     || (aggregate.ScheduledCount > 0 && aggregate.PausedCount == aggregate.ScheduledCount);

        return new JobScheduleItem(
            key.Name,
            key.Group,
            dataMap.GetString(MudAdminJob.ExecutorNameKey) ?? key.Name,
            description,
            aggregate.TriggerType,
            aggregate.Cron,
            aggregate.IntervalSeconds,
            aggregate.NextFireTime,
            paused,
            dataMap.GetString(MudAdminJob.JobParamsKey),
            QuartzJobScheduler.GetInt(dataMap, MudAdminJob.MaxRetryTimesKey, JobRetryDefaults.MaxRetryTimes),
            QuartzJobScheduler.GetInt(dataMap, MudAdminJob.RetryIntervalKey, JobRetryDefaults.RetryInterval),
            dataMap.GetString(MudAdminJob.DisplayNameKey),
            QuartzJobScheduler.ResolveTriggerState(
                aggregate.ScheduledCount, aggregate.PausedCount, aggregate.HasErrorTrigger,
                aggregate.BlockedCount, aggregate.CompleteCount));
    }
}
