namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 单个任务下全部（非手动）触发器的展示态聚合：替代投影循环里的 9 个散变量，
/// 使「触发器类型/Cron/间隔/下次触发 + 各状态计数」成为可独立断言的不可变单元。
/// </summary>
internal sealed record TriggerAggregate(
    string TriggerType,
    string? Cron,
    int? IntervalSeconds,
    DateTimeOffset? NextFireTime,
    int ScheduledCount,
    int PausedCount,
    int BlockedCount,
    int CompleteCount,
    bool HasErrorTrigger)
{
    /// <summary>空聚合（任务尚未挂触发器时的初值）</summary>
    public static TriggerAggregate Empty { get; } = new("manual", null, null, null, 0, 0, 0, 0, false);

    /// <summary>并入一个触发器及其调度状态，返回新聚合（调用方负责跳过手动触发器）</summary>
    public TriggerAggregate Apply(ITrigger trigger, TriggerState state)
    {
        var type = TriggerType;
        string? cron = Cron;
        int? intervalSeconds = IntervalSeconds;

        if (trigger is ICronTrigger { CronExpressionString: { } expression })
        {
            type = "cron";
            cron = expression;
            intervalSeconds = null;
        }
        else if (trigger is ISimpleTrigger simple && !string.Equals(type, "cron", StringComparison.Ordinal))
        {
            type = "interval";
            intervalSeconds = (int)Math.Round(simple.RepeatInterval.TotalSeconds);
        }
        else if (string.Equals(type, "manual", StringComparison.Ordinal))
        {
            // 其它触发器（日历/日间）按固定间隔口径展示
            type = "interval";
        }

        DateTimeOffset? nextFireTime = NextFireTime;
        if (trigger.NextFireTimeUtc is { } fireTime && (nextFireTime is null || fireTime < nextFireTime))
        {
            nextFireTime = fireTime;
        }

        return this with
        {
            TriggerType = type,
            Cron = cron,
            IntervalSeconds = intervalSeconds,
            NextFireTime = nextFireTime,
            ScheduledCount = ScheduledCount + 1,
            PausedCount = state == TriggerState.Paused ? PausedCount + 1 : PausedCount,
            BlockedCount = state == TriggerState.Blocked ? BlockedCount + 1 : BlockedCount,
            CompleteCount = state == TriggerState.Complete ? CompleteCount + 1 : CompleteCount,
            HasErrorTrigger = HasErrorTrigger || state == TriggerState.Error
        };
    }
}
