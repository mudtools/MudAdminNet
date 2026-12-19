using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 自定义定时任务拓扑收敛的唯一实现（与系统任务共用 <see cref="JobTopology"/> 的 JobDetail/Trigger 组装）。
/// 期望态 = sys_job 中「执行器存在且已开放自定义调度」的定义；分组固定 <c>custom</c>，
/// 键为 <c>custom-{JobId}</c>，触发器键 <c>custom-{JobId}-trigger</c>。
/// </summary>
internal static partial class CustomJobTopology
{
    /// <summary>
    /// 把一套定义快照收敛到指定调度器：物化缺失/漂移的 JobDetail 与触发器、
    /// 同步定义级暂停态，并在全部成功后清理本分组中已删除定义的孤儿任务。
    /// 调用方负责「读取失败保留现有拓扑」——本方法只处理已拿到的快照。
    /// <para>
    /// 定义范围由 <see cref="TopologyContext.ScopeExecutorNames"/> 限定：合并执行端的注册表是全局并集，
    /// 必须按执行端切分，否则 A 执行端的定义会被 B 调度器一并物化并重复执行；
    /// 单调度器宿主传 null 表示全部归属本端。
    /// </para>
    /// </summary>
    internal static async Task SyncOnceAsync(TopologyContext context,
        IReadOnlyList<CustomJobDefinitionSnapshot> definitions, CancellationToken cancellationToken)
    {
        var scheduler = context.Scheduler;
        var registry = context.Registry;
        var cronZone = context.CronZone;
        var logger = context.Logger;
        var scopeExecutorNames = context.ScopeExecutorNames;

        var expected = new HashSet<JobKey>();
        var applied = 0;
        var skipped = 0;

        foreach (var definition in definitions)
        {
            if (scopeExecutorNames is not null && !scopeExecutorNames.Contains(definition.ExecutorName))
            {
                skipped++;
                continue;
            }

            var descriptor = registry.Resolve(definition.ExecutorName);
            // 执行器不存在或未开放：列表展示 executorMissing，本轮不写拓扑（不产生半生效任务）
            if (descriptor is null || !descriptor.CustomSchedulable)
            {
                skipped++;
                continue;
            }

            var key = new JobKey(definition.JobKey, SchedulingConstants.CustomGroup);
            expected.Add(key);

            var persistedWfContext = await JobTopology.ReadPersistedWfContextAsync(scheduler, key, cancellationToken);
            var detail = JobTopology.CreateJobDetail(new JobDefinitionSpec
            {
                Descriptor = descriptor,
                Key = key,
                DisplayName = definition.JobName,
                JobParams = definition.JobParams,
                MaxRetryTimesOverride = definition.MaxRetryTimes,
                RetryIntervalOverride = definition.RetryInterval,
                PersistedWfContext = persistedWfContext
            });
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);

            var triggerKey = new TriggerKey($"{definition.JobKey}-trigger", SchedulingConstants.CustomGroup);
            if (string.Equals(definition.TriggerType, CustomJobTriggerTypes.Manual, StringComparison.Ordinal))
            {
                // 仅手动：不允许残留历史触发器，否则"改成手动"后仍会按旧计划跑
                if (await scheduler.GetTrigger(triggerKey, cancellationToken) is not null)
                {
                    await scheduler.UnscheduleJob(triggerKey, cancellationToken);
                }
            }
            else
            {
                var trigger = JobTopology.BuildTrigger(key, triggerKey.Name, triggerKey.Group,
                    definition.CronExpression, definition.IntervalSeconds, cronZone);
                if (trigger is not null)
                {
                    await JobTopology.EnsureTriggerAsync(scheduler, trigger, cancellationToken);
                }
            }

            await ApplyPausedStateAsync(scheduler, key, definition.Paused, cancellationToken);
            applied++;
        }

        await RemoveOrphansAsync(scheduler, expected, logger, cancellationToken);
        Log.LogInformation0(logger, applied, skipped);
    }

    /// <summary>
    /// 定义级暂停：PauseJob/ResumeJob 连同其触发器一起暂停/恢复。
    /// 「仅手动」任务没有触发器，暂停语义已由「不建触发器」表达，无需处理。
    /// </summary>
    private static async Task ApplyPausedStateAsync(IScheduler scheduler, JobKey key, bool paused,
        CancellationToken cancellationToken)
    {
        var triggers = await scheduler.GetTriggersOfJob(key, cancellationToken);
        if (triggers.Count == 0)
        {
            return;
        }

        var currentlyPaused = true;
        foreach (var trigger in triggers)
        {
            if (await scheduler.GetTriggerState(trigger.Key, cancellationToken) != TriggerState.Paused)
            {
                currentlyPaused = false;
                break;
            }
        }

        if (paused == currentlyPaused)
        {
            return;
        }

        if (paused)
        {
            await scheduler.PauseJob(key, cancellationToken);
        }
        else
        {
            await scheduler.ResumeJob(key, cancellationToken);
        }
    }

    /// <summary>清理本分组中不在期望集合的任务（定义已删除；连带触发器一并删除）</summary>
    private static async Task RemoveOrphansAsync(IScheduler scheduler, HashSet<JobKey> expected,
        ILogger logger, CancellationToken cancellationToken)
    {
        var actual = await scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(SchedulingConstants.CustomGroup),
            cancellationToken);
        var orphans = actual.Where(key => !expected.Contains(key)).ToList();
        if (orphans.Count == 0)
        {
            return;
        }

        await scheduler.DeleteJobs(orphans, cancellationToken);
        Log.LogInformation1(logger, orphans.Count);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "自定义任务收敛完成：应用 {Applied} 个，跳过 {Skipped} 个")]
        public static partial void LogInformation0(ILogger logger, int applied, int skipped);

        [LoggerMessage(Level = LogLevel.Information, Message = "已清理 {Count} 个自定义任务孤儿")]
        public static partial void LogInformation1(ILogger logger, int count);
    }
}
