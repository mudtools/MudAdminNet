namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 调度器访问端口（封装 Quartz IScheduler 的常用管理操作；供管理 API 与测试使用）。
/// 本端口为跨层能力抽象：定义于 Contracts（零基础设施依赖，控制器/应用层可引用），
/// 由基础设施层 QuartzJobScheduler 实现（docs/需求说明-01-系统基础设施.md 依赖方向）。
/// </summary>
public interface IJobScheduler
{
    /// <summary>
    /// 管理面是否可写：仅当管理端与执行端共享 AdoJobStore 时为 true。
    /// 内存模式下两个宿主各持一个 RAMJobStore，触发/暂停/恢复只作用于本进程，必须向前端如实降级。
    /// </summary>
    bool Manageable { get; }

    /// <summary>触发某个已注册的执行器（按执行器名找到 JobKey 后 TriggerJob）</summary>
    Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null, CancellationToken ct = default);

    /// <summary>
    /// 按 JobKey + 分组触发任务（自定义定时任务寻址用；系统任务继续走 <see cref="TriggerAsync"/>）。
    /// 只叠加本次显式提供的参数与上下文，未传的键沿用 JobDetail 持久值。
    /// </summary>
    Task TriggerByKeyAsync(string jobKey, string group, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default);

    /// <summary>暂停指定分组（或全部）任务</summary>
    Task PauseAsync(string group = "mudadmin", CancellationToken ct = default);

    /// <summary>恢复指定分组（或全部）任务</summary>
    Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default);

    /// <summary>暂停单个任务（JobKey = name + group）</summary>
    Task PauseJobAsync(string name, string group, CancellationToken ct = default);

    /// <summary>恢复单个任务（JobKey = name + group）</summary>
    Task ResumeJobAsync(string name, string group, CancellationToken ct = default);

    /// <summary>调度器内的任务视图（触发器类型、下次触发时间、暂停态；不含执行历史）</summary>
    Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default);
}

/// <summary>
/// 单个任务在调度器中的运行态描述（对应 Quartz JobDetail + Trigger 投影）。
/// <paramref name="Name"/>/<paramref name="Group"/> 即 Quartz JobKey；<paramref name="ExecutorName"/> 取 JobDataMap。
/// <paramref name="TriggerState"/> 为 Quartz TriggerState 名称（NORMAL/PAUSED/ERROR/COMPLETE/BLOCKED/NONE；无触发器为 null），
/// 用于区分「人为暂停」与「触发器异常」。
/// </summary>
public sealed record JobScheduleItem(
    string Name,
    string Group,
    string ExecutorName,
    string? Description,
    string TriggerType,
    string? Cron,
    int? IntervalSeconds,
    DateTimeOffset? NextFireTimeUtc,
    bool Paused,
    string? JobParams = null,
    int MaxRetryTimes = JobRetryDefaults.MaxRetryTimes,
    int RetryInterval = JobRetryDefaults.RetryInterval,
    string? DisplayName = null,
    string? TriggerState = null)
{
    /// <summary>是否有触发器（false 表示只能手动触发）</summary>
    public bool Scheduled => !string.Equals(TriggerType, "manual", StringComparison.Ordinal);
}
