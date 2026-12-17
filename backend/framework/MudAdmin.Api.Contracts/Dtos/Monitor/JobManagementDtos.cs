using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>调度任务信息（Quartz 管理 API 响应体，/monitor/job/list）</summary>
/// <param name="Name">执行器名或自定义任务 JobKey（Quartz JobKey.Name，日志/单任务操作按它归并）</param>
/// <param name="Group">任务分组（Quartz JobKey.Group）</param>
/// <param name="Executor">执行器标识（系统任务与 Name 一致；自定义任务为定义的执行器名）</param>
/// <param name="TriggerType">cron / interval / manual</param>
/// <param name="Manageable">管理面是否可写（AdoJobStore 共享才为 true；只约束运行时操作）</param>
/// <param name="JobId">自定义任务定义 ID（字符串，超 JS 安全整数；系统任务为 null）</param>
/// <param name="JobKey">自定义任务 Quartz JobKey.Name（custom-{JobId}；系统任务同 Name）</param>
/// <param name="DisplayName">自定义任务展示名（job_name；系统任务为 null）</param>
/// <param name="Source">来源：system / custom（仅自定义任务返回）</param>
/// <param name="SyncState">自定义任务同步状态：synced / pending / executorMissing（仅自定义任务返回）</param>
/// <param name="TriggerState">触发器状态（Quartz 聚合口径：NORMAL/PAUSED/ERROR/COMPLETE/BLOCKED；无触发器为 null），用于区分「人为暂停」与「触发器异常」</param>
public sealed record JobInfoVo(
    string Name,
    string Group,
    string Executor,
    string? Description,
    int MaxRetryTimes,
    int RetryInterval,
    bool Scheduled,
    string TriggerType,
    string? Cron,
    int? IntervalSeconds,
    DateTimeOffset? NextFireTime,
    bool Paused,
    bool Manageable,
    string? JobParams = null,
    bool Registered = true,
    string? JobId = null,
    string? JobKey = null,
    string? DisplayName = null,
    string? Source = null,
    string? SyncState = null,
    string? TriggerState = null);

/// <summary>调度任务导出模型（POST /monitor/job/export）</summary>
public class JobInfoExportVo
{
    /// <summary>任务名称</summary>
    [ExcelColumn("任务名称", Order = 1)]
    public string? Name { get; set; }

    /// <summary>分组</summary>
    [ExcelColumn("分组", Order = 2)]
    public string? Group { get; set; }

    /// <summary>说明</summary>
    [ExcelColumn("说明", Order = 3)]
    public string? Description { get; set; }

    /// <summary>触发方式</summary>
    [ExcelColumn("触发方式", Order = 4,
        ReadConverterExp = "cron=Cron,interval=固定间隔,manual=仅手动")]
    public string? TriggerType { get; set; }

    /// <summary>计划（Cron 表达式或固定间隔秒数）</summary>
    [ExcelColumn("计划", Order = 5)]
    public string? Plan { get; set; }

    /// <summary>下次触发时间</summary>
    [ExcelColumn("下次触发", Order = 6)]
    public DateTime? NextFireTime { get; set; }

    /// <summary>状态</summary>
    [ExcelColumn("状态", Order = 7)]
    public string? Status { get; set; }

    /// <summary>重试策略</summary>
    [ExcelColumn("重试", Order = 8)]
    public string? Retry { get; set; }

    /// <summary>调度宿主管理能力（内存 JobStore 下为只读）</summary>
    [ExcelColumn("可管理", Order = 9)]
    public string? Manageable { get; set; }

    /// <summary>执行端是否已注册该任务（未注册时无法触发/暂停）</summary>
    [ExcelColumn("已注册", Order = 10)]
    public string? Registered { get; set; }

    /// <summary>来源（系统 / 自定义；仅自定义任务有值）</summary>
    [ExcelColumn("来源", Order = 11)]
    public string? Source { get; set; }

    /// <summary>同步状态（synced / pending / executorMissing；仅自定义任务有值）</summary>
    [ExcelColumn("同步状态", Order = 12)]
    public string? SyncState { get; set; }

    /// <summary>列表行 → 导出行（状态区分“仅手动 / 已暂停 / 运行中”，与页面语义一致）</summary>
    public static JobInfoExportVo From(JobInfoVo job) => new()
    {
        Name = job.Name,
        Group = job.Group,
        Description = job.Description,
        TriggerType = job.TriggerType switch
        {
            "cron" => "Cron",
            "interval" => "固定间隔",
            "manual" => "仅手动",
            _ => job.TriggerType
        },
        Plan = job.Cron ?? (job.IntervalSeconds is { } interval ? $"每 {interval}s" : "-"),
        NextFireTime = job.NextFireTime?.UtcDateTime,
        Status = !job.Scheduled ? "仅手动" : job.Paused ? "已暂停" : "运行中",
        Retry = $"{job.MaxRetryTimes} 次 / {job.RetryInterval}s",
        Manageable = job.Manageable ? "是" : "否（仅观察）",
        Registered = job.Registered ? "是" : "否",
        Source = job.Source switch
        {
            CustomJobSources.Custom => "自定义",
            CustomJobSources.System => "系统",
            _ => null
        },
        SyncState = job.SyncState switch
        {
            CustomJobSyncStates.Synced => "已同步",
            CustomJobSyncStates.Pending => "待收敛",
            CustomJobSyncStates.ExecutorMissing => "执行器未开放",
            _ => null
        }
    };
}

/// <summary>触发任务请求体（name=旧执行器名寻址；jobKey+group=自定义任务寻址；二选一）</summary>
public sealed record TriggerJobRequest(string? Name, string? JobKey, string? Group, string? JobParams, string? WfContext);

/// <summary>
/// 自定义定时任务请求体（新增时 JobId 为空；修改时必填且 ExecutorName 必须与原值一致）。
/// </summary>
public sealed record CustomJobBo(
    long? JobId,
    string? JobName,
    string? ExecutorName,
    string? TriggerType,
    string? CronExpression,
    int? IntervalSeconds,
    string? JobParams,
    int? MaxRetryTimes,
    int? RetryInterval,
    string? Description,
    bool Paused);

/// <summary>自定义定时任务视图对象（列表/详情/保存响应共用；JobId 序列化为字符串）</summary>
public sealed record CustomJobVo(
    string JobId,
    string JobKey,
    string JobName,
    string ExecutorName,
    string JobGroup,
    string? Description,
    string TriggerType,
    string? CronExpression,
    int? IntervalSeconds,
    string? JobParams,
    int? MaxRetryTimes,
    int? RetryInterval,
    bool Paused,
    DateTime? CreateTime,
    DateTime? UpdateTime);

/// <summary>可开放执行器目录项（GET /monitor/job/executors；AI 执行器目录工具同口径复用）</summary>
public sealed record CustomJobExecutorVo(
    string Name,
    string? Description,
    string? ParamsHint,
    bool ParamsRequired)
{
    /// <summary>执行器分组</summary>
    public string? Group { get; init; }

    /// <summary>是否开放自定义调度</summary>
    public bool CustomSchedulable { get; init; }

    /// <summary>执行参数语义契约（JSON Schema 子集文本；无契约为 null）</summary>
    public string? ParamsSchema { get; init; }

    /// <summary>默认最大重试次数</summary>
    public int MaxRetryTimes { get; init; }

    /// <summary>默认重试间隔（秒）</summary>
    public int RetryInterval { get; init; }
}

/// <summary>暂停/恢复分组请求体（默认 mudadmin 组）</summary>
public sealed record JobGroupRequest(string Group = "mudadmin");

/// <summary>调度实例（运维页「实例」Tab；Current 标记当前宿主）</summary>
public sealed record JobInstanceVo(
    string InstanceId,
    string Role,
    DateTimeOffset? LastHeartbeatAt,
    bool Online,
    bool Current);

/// <summary>执行端运行态常量（<see cref="JobOverviewVo"/> 的 WorkerStatus 取值；判定口径见 docs/需求说明-06-AI知识库.md §F1）</summary>
public static class JobWorkerStatus
{
    /// <summary>存在在线执行端（role=worker 且心跳有效）</summary>
    public const string Online = "online";

    /// <summary>存在执行端实例记录但全部心跳过期（已失联）</summary>
    public const string Offline = "offline";

    /// <summary>Redis 注册表中无任何执行端记录（从未启动或未完成注册）</summary>
    public const string NoRecord = "noRecord";

    /// <summary>单机注册表（InstanceRegistry=Single）无跨进程事实，无法检测</summary>
    public const string Undetectable = "undetectable";
}

/// <summary>
/// 调度概览（运维页「概览」Tab；窗口由 hours 指定）。
/// OnlineInstances 仍为全部角色在线数（含管理端自身，保留历史口径）；
/// 执行端口径用 WorkerStatus/WorkerOnlineCount（docs/需求说明-06-AI知识库.md）：只在 Redis 注册表下判定，
/// 单机注册表恒为 undetectable（不误报执行端离线）。
/// </summary>
public sealed record JobOverviewVo(
    int Hours,
    int Executions,
    int Success,
    int Failed,
    double SuccessRate,
    long AverageCostMs,
    int OnlineInstances,
    string WorkerStatus,
    int WorkerOnlineCount,
    string InstanceRegistry,
    bool UseAdoStore,
    IReadOnlyList<JobFailureTopVo> FailureTop,
    IReadOnlyList<JobUpcomingVo> Upcoming);

/// <summary>失败 Top N（按任务+分组聚合）</summary>
public sealed record JobFailureTopVo(string JobName, string JobGroup, int Failures, DateTimeOffset? LastFailureAt, string? JobDisplayName = null);

/// <summary>即将触发 Top N（来自 Quartz NextFireTimeUtc）</summary>
public sealed record JobUpcomingVo(
    string JobName,
    string JobGroup,
    DateTimeOffset NextFireTime,
    string? Cron,
    int? IntervalSeconds,
    string? JobDisplayName = null);

/// <summary>调度执行日志视图对象（sys_job_log；MudAdminJob 执行终态）</summary>
public sealed record SysJobLogVo(
    long JobLogId,
    string? JobName,
    string? JobGroup,
    string? ExecutorName,
    string? JobParams,
    string? Status,
    string? JobMessage,
    string? ExceptionInfo,
    DateTime? StartTime,
    DateTime? StopTime,
    long CostTime,
    string? LogType = null,
    string? JobDisplayName = null,
    string? MisfireReasonCode = null,
    int? MisfireCount = null,
    DateTime? LastMisfireTime = null);

/// <summary>调度执行日志导出模型（POST /monitor/jobLog/export；异常摘要保留原文，便于排障）</summary>
public class SysJobLogExportVo
{
    /// <summary>日志序号</summary>
    [ExcelColumn("日志序号", Order = 1)]
    public long JobLogId { get; set; }

    /// <summary>任务名称</summary>
    [ExcelColumn("任务名称", Order = 2)]
    public string? JobName { get; set; }

    /// <summary>任务分组</summary>
    [ExcelColumn("任务分组", Order = 3)]
    public string? JobGroup { get; set; }

    /// <summary>展示名（自定义任务为 sys_job.job_name，系统任务回退为任务名）</summary>
    [ExcelColumn("展示名", Order = 4)]
    public string? JobDisplayName { get; set; }

    /// <summary>执行器</summary>
    [ExcelColumn("执行器", Order = 5)]
    public string? ExecutorName { get; set; }

    /// <summary>任务参数</summary>
    [ExcelColumn("任务参数", Order = 6)]
    public string? JobParams { get; set; }

    /// <summary>执行状态（0成功 1失败）</summary>
    [ExcelColumn("执行状态", Order = 7, ReadConverterExp = "0=成功,1=失败")]
    public string? Status { get; set; }

    /// <summary>执行消息</summary>
    [ExcelColumn("执行消息", Order = 8)]
    public string? JobMessage { get; set; }

    /// <summary>异常摘要</summary>
    [ExcelColumn("异常摘要", Order = 9)]
    public string? ExceptionInfo { get; set; }

    /// <summary>开始时间</summary>
    [ExcelColumn("开始时间", Order = 10)]
    public DateTime? StartTime { get; set; }

    /// <summary>结束时间</summary>
    [ExcelColumn("结束时间", Order = 11)]
    public DateTime? StopTime { get; set; }

    /// <summary>耗时（毫秒）</summary>
    [ExcelColumn("耗时(毫秒)", Order = 12)]
    public long CostTime { get; set; }

    /// <summary>日志类型（执行 / misfire 补偿）</summary>
    [ExcelColumn("日志类型", Order = 13, ReadConverterExp = "execution=执行,misfire=misfire 补偿")]
    public string? LogType { get; set; }
}

/// <summary>调度执行日志查询对象（jobName 模糊、jobGroup/executorName 等值、status 等值；时间区间走 params[beginTime/endTime]）</summary>
public class SysJobLogBo
{
    /// <summary>任务名（模糊）</summary>
    public string? JobName { get; set; }

    /// <summary>任务分组（等值）</summary>
    public string? JobGroup { get; set; }

    /// <summary>执行器名（等值）</summary>
    public string? ExecutorName { get; set; }

    /// <summary>执行状态（0成功 1失败）</summary>
    public string? Status { get; set; }

    /// <summary>日志类型（execution / misfire；空 = 全部）</summary>
    public string? LogType { get; set; }
}
