using System.Globalization;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Broadcast;

/// <summary>
/// 广播任务 JobDataMap 的唯一构造点：单执行端与合并执行端的接收端必须写入同一组键，
/// 否则同一执行器从不同注入口触发时行为会不一致（缺 broadcastDelivered 还会造成广播回环）。
/// </summary>
internal static class BroadcastJobData
{
    public static JobDataMap Build(JobExecutorDescriptor descriptor, BroadcastMessage message) => new()
    {
        [MudAdminJob.ExecutorNameKey] = descriptor.Name,
        [MudAdminJob.JobParamsKey] = message.JobParams ?? string.Empty,
        [MudAdminJob.WfContextKey] = message.WfContext ?? string.Empty,
        [MudAdminJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture),
        [MudAdminJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture),
        [MudAdminJob.BroadcastDeliveredKey] = "true"
    };
}
