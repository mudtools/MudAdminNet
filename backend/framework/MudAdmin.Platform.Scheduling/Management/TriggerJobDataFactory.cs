namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 手动触发的 JobDataMap 唯一拼装处：执行器名 + 本次显式提供的参数/上下文，
/// 未传的键沿用 JobDetail 持久值（MergedJobDataMap 语义）。
/// 单调度器按执行器触发、聚合调度器按 JobKey 触发共用本类，避免各处复制覆盖规则。
/// </summary>
internal static class TriggerJobDataFactory
{
    /// <summary>按执行器描述构造触发数据（executorName 取注册表解析结果）</summary>
    public static JobDataMap CreateForDescriptor(JobExecutorDescriptor descriptor, string? jobParams,
        string? wfContext)
    {
        var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name };
        AppendExplicit(data, jobParams, wfContext);
        return data;
    }

    /// <summary>按 JobKey 触发时构造数据（executorName 缺省回退 JobKey.Name）</summary>
    public static JobDataMap CreateForKeyed(string? persistedExecutorName, JobKey key, string? jobParams,
        string? wfContext)
    {
        var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = persistedExecutorName ?? key.Name };
        AppendExplicit(data, jobParams, wfContext);
        return data;
    }

    private static void AppendExplicit(JobDataMap data, string? jobParams, string? wfContext)
    {
        if (jobParams is not null)
        {
            data[MudAdminJob.JobParamsKey] = jobParams;
        }

        if (wfContext is not null)
        {
            data[MudAdminJob.WfContextKey] = wfContext;
        }
    }
}
