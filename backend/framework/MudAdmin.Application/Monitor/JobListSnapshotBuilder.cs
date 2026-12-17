using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.Monitor;

/// <summary>
/// 调度任务列表快照归并器（GAP-9）：把「执行器定义 + Quartz 运行态 + sys_job 自定义定义」合并为统一的
/// <see cref="JobInfoVo"/> 行，是管理端列表与 AI 工具「任务列表」的唯一口径来源。
/// 纯函数、无 I/O：调用方各自取数后合并，避免同一套合并规则在两处漂移。
/// </summary>
public static class JobListSnapshotBuilder
{
    /// <summary>
    /// 合并出按「示例分组恒在后、再按分组/名称」排序的任务行。
    /// </summary>
    /// <param name="manageable">管理面是否可写（内存 JobStore 下为 false）</param>
    /// <param name="runtime">Quartz 运行态（IJobScheduler.GetJobsAsync；空集合表示执行端未连接）</param>
    /// <param name="executors">当前构建的执行器注册表快照</param>
    /// <param name="definitions">sys_job 自定义任务定义（可为空）</param>
    public static List<JobInfoVo> Build(
        bool manageable,
        IReadOnlyList<JobScheduleItem> runtime,
        IReadOnlyDictionary<string, JobExecutorDescriptor> executors,
        IReadOnlyList<CustomJobVo> definitions)
    {
        var items = new Dictionary<string, JobInfoVo>(StringComparer.OrdinalIgnoreCase);

        // 运行态按 Quartz JobKey（分组 + 任务键）归并：系统任务的键即执行器名，自定义任务的键为 custom-{JobId}
        foreach (var job in runtime)
        {
            var descriptor = Resolve(executors, job.ExecutorName);
            items[RowKey(job.Group, job.Name)] = new JobInfoVo(
                job.Name,
                job.Group,
                job.ExecutorName,
                descriptor?.Description ?? job.Description,
                job.MaxRetryTimes,
                job.RetryInterval,
                job.Scheduled,
                job.TriggerType,
                job.Cron,
                job.IntervalSeconds,
                job.NextFireTimeUtc,
                job.Paused,
                manageable,
                job.JobParams,
                descriptor is not null,
                Source: CustomJobSources.System,
                TriggerState: job.TriggerState);
        }

        // 执行端尚未注册的执行器也要可见（Registered=false），否则管理面看不出"为什么触发/暂停不生效"
        foreach (var descriptor in executors.Values.Where(item => !items.ContainsKey(RowKey(item.Group, item.Name))))
        {
            items[RowKey(descriptor.Group, descriptor.Name)] = new JobInfoVo(descriptor.Name, descriptor.Group,
                descriptor.Name, descriptor.Description, descriptor.MaxRetryTimes, descriptor.RetryInterval,
                false, "manual", null, null, null, false, manageable, null, false,
                Source: CustomJobSources.System);
        }

        // 合并自定义定义（sys_job）：即使执行端尚未物化也必须在列表中可见，
        // 同步状态表达「是否已落到调度器」而不是 registered
        foreach (var definition in definitions)
        {
            var rowKey = RowKey(definition.JobGroup, definition.JobKey);
            var hasRuntime = items.TryGetValue(rowKey, out var current);
            var runtimeItem = hasRuntime ? current : null;
            var descriptor = Resolve(executors, definition.ExecutorName);
            var executorMissing = descriptor is null || !descriptor.CustomSchedulable;

            var syncState = executorMissing
                ? CustomJobSyncStates.ExecutorMissing
                : runtimeItem is null
                    ? CustomJobSyncStates.Pending
                    : IsRuntimeInSync(runtimeItem, definition) ? CustomJobSyncStates.Synced : CustomJobSyncStates.Pending;

            items[rowKey] = new JobInfoVo(
                Name: definition.JobKey,
                Group: definition.JobGroup,
                Executor: definition.ExecutorName,
                Description: definition.Description,
                MaxRetryTimes: definition.MaxRetryTimes ?? descriptor?.MaxRetryTimes ?? runtimeItem?.MaxRetryTimes ?? 0,
                RetryInterval: definition.RetryInterval ?? descriptor?.RetryInterval ?? runtimeItem?.RetryInterval ?? 0,
                Scheduled: !string.Equals(definition.TriggerType, CustomJobTriggerTypes.Manual, StringComparison.Ordinal),
                TriggerType: definition.TriggerType,
                Cron: definition.CronExpression,
                IntervalSeconds: definition.IntervalSeconds,
                NextFireTime: runtimeItem?.NextFireTime,
                Paused: runtimeItem?.Paused ?? definition.Paused,
                Manageable: manageable,
                JobParams: definition.JobParams,
                Registered: true,
                JobId: definition.JobId,
                JobKey: definition.JobKey,
                DisplayName: definition.JobName,
                Source: CustomJobSources.Custom,
                SyncState: syncState,
                TriggerState: runtimeItem?.TriggerState);
        }

        return items.Values
            // 示例分组（demo）恒展示在生产分组之后：演示任务无默认触发器，不应挤占运维视线
            .OrderBy(job => string.Equals(job.Group, SchedulingConstants.DemoGroup,
                StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(job => job.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(job => job.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static JobExecutorDescriptor? Resolve(
        IReadOnlyDictionary<string, JobExecutorDescriptor> executors, string executorName)
        => executors.TryGetValue(executorName, out var descriptor) ? descriptor : null;

    /// <summary>Quartz JobKey 归并键：分组 + 任务键（\u001f 为不可见分隔符，避免名称含分隔字符时碰撞）</summary>
    private static string RowKey(string group, string name) => $"{group}\u001f{name}";

    /// <summary>运行态计划是否与定义一致（只比对触发计划；重试覆盖不参与）</summary>
    private static bool IsRuntimeInSync(JobInfoVo runtime, CustomJobVo definition)
        => string.Equals(runtime.TriggerType, definition.TriggerType, StringComparison.Ordinal)
            && string.Equals(runtime.Cron, definition.CronExpression, StringComparison.Ordinal)
            && runtime.IntervalSeconds == definition.IntervalSeconds;
}
