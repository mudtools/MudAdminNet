using System.Globalization;

using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// Quartz 拓扑构建的唯一实现（DEV-12）：系统任务引导与自定义任务同步器共用本类的
/// JobDetail/Trigger 组装与幂等写入，禁止第二份键值拼装——两边各拼一次必然漂移
/// （例如漏掉 displayName 会让日志展示名回退成 JobKey）。
/// </summary>
internal static partial class JobTopology
{
    /// <summary>
    /// 构建 JobDetail：身份 = JobKey（系统任务为执行器名，自定义任务为 custom-{JobId}）。
    /// 重试策略单一来源：覆盖值 → 特性声明 → 缺省值；解析结果落在 JobDataMap，执行期直接读取。
    /// </summary>
    internal static IJobDetail CreateJobDetail(JobExecutorDescriptor descriptor, JobKey key, string displayName,
        string? description, string? jobParams, int? maxRetryTimesOverride, int? retryIntervalOverride,
        string? persistedWfContext)
        => JobBuilder.Create().OfType(descriptor.JobType)
            .WithIdentity(key)
            .WithDescription(description ?? displayName)
            .StoreDurably()
            .UsingJobData(MudAdminJob.ExecutorNameKey, descriptor.Name)
            .UsingJobData(MudAdminJob.DisplayNameKey, displayName)
            .UsingJobData(MudAdminJob.JobParamsKey, jobParams ?? string.Empty)
            // 执行期由 DAG 任务回写的上下文不能因重启丢失（配置不承载 wfContext）
            .UsingJobData(MudAdminJob.WfContextKey, persistedWfContext ?? string.Empty)
            .UsingJobData(MudAdminJob.MaxRetryTimesKey,
                (maxRetryTimesOverride ?? descriptor.MaxRetryTimes).ToString(CultureInfo.InvariantCulture))
            .UsingJobData(MudAdminJob.RetryIntervalKey,
                (retryIntervalOverride ?? descriptor.RetryInterval).ToString(CultureInfo.InvariantCulture))
            .Build();

    /// <summary>读取已持久化的 DAG 上下文（JobDetail 不存在时返回 null）</summary>
    internal static async Task<string?> ReadPersistedWfContextAsync(IScheduler scheduler, JobKey key,
        CancellationToken ct)
    {
        var existing = await scheduler.GetJobDetail(key, ct);
        return existing?.JobDataMap.GetString(MudAdminJob.WfContextKey);
    }

    /// <summary>
    /// 幂等写入触发器：不存在则以 Keep 入队（并发启动不会互相覆盖）；计划未变则完全不动，
    /// 避免重启把 NextFireTime 重排；计划变更才替换为最新配置。
    /// 替换会把触发态重置为 Normal，因此替换前记录"触发器暂停 / 分组暂停"并在替换后恢复。
    /// </summary>
    internal static async Task EnsureTriggerAsync(IScheduler scheduler, ITrigger trigger, CancellationToken ct)
    {
        var existing = await scheduler.GetTrigger(trigger.Key, ct);
        if (existing is null)
        {
            await scheduler.ScheduleTrigger(trigger, TriggerConflict.Keep, ct);
            return;
        }

        if (SameSchedule(existing, trigger))
        {
            return;
        }

        var paused = await scheduler.GetTriggerState(trigger.Key, ct) == TriggerState.Paused
                     || await scheduler.IsJobGroupPaused(trigger.Key.Group, ct);
        await scheduler.ScheduleTrigger(trigger, TriggerConflict.Replace, ct);
        if (paused && await scheduler.GetTriggerState(trigger.Key, ct) != TriggerState.Paused)
        {
            await scheduler.PauseTrigger(trigger.Key, ct);
        }
    }

    /// <summary>计划等价判定（Cron 表达式/时区/间隔与 misfire 策略一致即视为未变）</summary>
    internal static bool SameSchedule(ITrigger existing, ITrigger desired) => (existing, desired) switch
    {
        (ICronTrigger a, ICronTrigger b) =>
            string.Equals(a.CronExpressionString, b.CronExpressionString, StringComparison.Ordinal)
            && a.TimeZone.Id == b.TimeZone.Id
            && a.MisfireInstruction == b.MisfireInstruction,
        (ISimpleTrigger a, ISimpleTrigger b) =>
            a.RepeatInterval == b.RepeatInterval
            && a.RepeatCount == b.RepeatCount
            && a.MisfireInstruction == b.MisfireInstruction,
        _ => false
    };

    /// <summary>
    /// 期望态对账：调度器内本系统的触发器（键名以 <c>-trigger</c> 结尾且与被调度的 JobDetail 同组）
    /// 若不在当前配置的期望集合中则删除。只删触发器不删 JobDetail，也不触碰手动触发（默认组 MT_*）。
    /// <para>
    /// 自定义分组（<c>custom</c>）由 <see cref="CustomJobTopology"/> 独立收敛，必须整体跳过：
    /// 其触发器键不在系统配置的期望集合中，若不跳过会在每次启动时把刚物化的自定义触发器删光。
    /// </para>
    /// </summary>
    internal static async Task ReconcileSystemTriggersAsync(IScheduler scheduler,
        IReadOnlyCollection<JobScheduleOptions> configured, ILogger logger, CancellationToken ct)
    {
        var desired = configured
            .Where(job => !string.IsNullOrWhiteSpace(job.Cron) || job.IntervalSeconds is > 0)
            .Select(job => new TriggerKey($"{job.Name}-trigger", job.Group))
            .ToHashSet();

        var jobKeys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        foreach (var jobKey in jobKeys)
        {
            if (string.Equals(jobKey.Group, SchedulingConstants.CustomGroup, StringComparison.OrdinalIgnoreCase))
            {
                continue; // 自定义分组归 CustomJobTopology 收敛，系统配置对账不得触碰
            }

            var triggers = await scheduler.GetTriggersOfJob(jobKey, ct);
            var stale = triggers
                .Where(t => t.Key.Group == jobKey.Group
                            && t.Key.Name.EndsWith("-trigger", StringComparison.Ordinal)
                            && !desired.Contains(t.Key))
                .Select(t => t.Key)
                .ToList();
            if (stale.Count == 0)
            {
                continue;
            }

            await scheduler.UnscheduleJobs(stale, ct);
            Log.LogInformation6(logger, jobKey.Name, stale.Count);
        }
    }

    /// <summary>
    /// 构建触发器：Cron 优先；其次固定间隔（RepeatForever）；都没有 → 返回 null（durable job，手动触发）。
    /// misfire 策略显式声明：Cron 错过后补跑一次，Simple 立即补跑且不追加次数。
    /// </summary>
    internal static ITrigger? BuildTrigger(JobKey jobKey, string triggerName, string group, string? cron,
        int? intervalSeconds, TimeZoneInfo cronZone)
    {
        var builder = TriggerBuilder.Create().WithIdentity(triggerName, group);

        if (!string.IsNullOrWhiteSpace(cron))
        {
            return builder.WithCronSchedule(cron, b => b
                    .InTimeZone(cronZone)
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed))
                .ForJob(jobKey)
                .Build();
        }

        if (intervalSeconds is > 0)
        {
            return builder.WithSimpleSchedule(s => s
                    .WithInterval(TimeSpan.FromSeconds(intervalSeconds.Value))
                    .RepeatForever()
                    .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount))
                .ForJob(jobKey)
                .Build();
        }

        return null;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已清理任务 {Job} 的 {Count} 个过期触发器")]
        public static partial void LogInformation6(ILogger logger, string job, int count);
    }
}
