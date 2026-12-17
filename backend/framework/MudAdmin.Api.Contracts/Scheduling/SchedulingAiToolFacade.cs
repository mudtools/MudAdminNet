using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 触发计划解释端口（GAP-6）：把 Cron / 固定间隔换算为未来触发时刻，供 AI 与表单校验计划意图。
/// 定义于 Contracts（零基础设施依赖），实现位于调度适配器（Quartz CronExpression）。
/// </summary>
public interface ISchedulePlanExplainer
{
    /// <summary>
    /// 解释触发计划并返回未来 <paramref name="count"/> 次触发时刻（UTC）。
    /// 非法表达式返回 <see cref="SchedulePlanExplanationDto.Valid"/> = false 与原因，不抛异常。
    /// </summary>
    SchedulePlanExplanationDto Explain(string triggerType, string? cronExpression, int? intervalSeconds,
        int count, DateTimeOffset? fromTimeUtc);
}

/// <summary>触发计划解释结果</summary>
public sealed record SchedulePlanExplanationDto(
    string TriggerType,
    string? Expression,
    bool Valid,
    IReadOnlyList<DateTimeOffset> NextFireTimes,
    string HumanReadableNote);

/// <summary>执行器参数语义契约校验问题</summary>
public sealed record JobParameterValidationIssue(string Path, string Message);

/// <summary>
/// 调度中心 AI 只读诊断端口（A/B 层）：把「任务事实源」投影为模型可读的只读视图。
/// 定义于 Contracts，实现位于调度适配器（编排应用层查询 + 调度器运行态）。
/// </summary>
public interface ISchedulingAiToolFacade
{
    /// <summary>A1 调度概览（窗口内执行/成功率/失败 Top/即将触发/执行端状态）</summary>
    Task<JobOverviewVo> GetOverviewAsync(int hours, CancellationToken ct = default);

    /// <summary>A2 任务清单（系统 + 自定义定义归并运行态；keyword/group/source/paused 过滤）</summary>
    Task<IReadOnlyList<JobInfoVo>> GetJobListAsync(string? keyword, string? group, string? source,
        bool? paused, bool includeUnregistered, CancellationToken ct = default);

    /// <summary>A3 执行历史分页（时间倒序，页大小 ≤ 20）</summary>
    Task<PageResult<SysJobLogVo>> GetJobLogsAsync(string? jobName, string? executorName, string? status,
        string? logType, DateTime? beginTime, DateTime? endTime, string? keyword, int page, int pageSize,
        CancellationToken ct = default);

    /// <summary>A4 失败诊断（失败率、时间线、异常聚类、misfire 计数与规则命中）</summary>
    Task<JobDiagnosisVo> GetJobDiagnosisAsync(string jobName, string? group, int hours,
        CancellationToken ct = default);

    /// <summary>A5 单次执行详情（异常全文分段续读）</summary>
    Task<JobExecutionDetailVo?> GetJobExecutionDetailAsync(long jobLogId, int offset, int maxChars,
        CancellationToken ct = default);

    /// <summary>A6 执行端实例（可按角色过滤）</summary>
    Task<IReadOnlyList<JobInstanceVo>> GetJobInstancesAsync(string? role, CancellationToken ct = default);

    /// <summary>A7 misfire 记录（log_type=misfire，按时间倒序）</summary>
    Task<IReadOnlyList<SysJobLogVo>> GetMisfireRecordsAsync(string? jobName, string? group,
        DateTime? beginTime, DateTime? endTime, int pageSize, CancellationToken ct = default);

    /// <summary>B1 可调度执行器目录（仅开放自定义调度的执行器，排除 demo 分组）</summary>
    IReadOnlyList<CustomJobExecutorVo> GetExecutorDirectoryAsync(string? keyword,
        CancellationToken ct = default);

    /// <summary>B2 自定义任务定义与同步状态（jobId/jobKey/jobName 至少一个）</summary>
    Task<JobInfoVo?> GetCustomJobDefinitionAsync(long? jobId, string? jobKey, string? jobName,
        CancellationToken ct = default);

    /// <summary>B3 触发计划解释（Cron 未来触发时刻）</summary>
    SchedulePlanExplanationDto ExplainTriggerPlanAsync(string triggerType, string? cronExpression,
        int? intervalSeconds, int count, DateTimeOffset? fromTimeUtc, CancellationToken ct = default);

    /// <summary>B4 调度配置快照（内存/持久化形态与管理面可写性）</summary>
    SchedulerConfigSnapshotVo GetSchedulerConfigAsync(CancellationToken ct = default);

    /// <summary>C1 手动触发预检（管理面可写、寻址唯一、执行器存在、参数契约）</summary>
    Task<TriggerJobPrecheckVo> PrecheckTriggerAsync(string? executorName, string? jobKey, string? group,
        string? jobParams, CancellationToken ct = default);

    /// <summary>C2 暂停/恢复预检（管理面可写、任务存在于调度器）</summary>
    Task<JobTargetPrecheckVo> PrecheckPauseAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default);

    /// <summary>C2 暂停/恢复预检（管理面可写、任务存在于调度器）</summary>
    Task<JobTargetPrecheckVo> PrecheckResumeAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default);

    /// <summary>C3 新建自定义任务预检（全套命令规则 + 参数契约 + 名称唯一）</summary>
    Task<JobMutationPrecheckVo> PrecheckAddJobAsync(CustomJobBo body, CancellationToken ct = default);

    /// <summary>C4 修改自定义任务预检（执行器不可变 + 全套命令规则）</summary>
    Task<JobMutationPrecheckVo> PrecheckUpdateJobAsync(long jobId, CustomJobBo body,
        CancellationToken ct = default);

    /// <summary>校验执行器参数是否满足其语义契约（C 层提案与表单共用）</summary>
    IReadOnlyList<JobParameterValidationIssue> ValidateJobParameters(string executorName, string? jobParams);
}

/// <summary>动作预检问题（Code 为稳定错误码，Message 为中文说明）</summary>
public sealed record JobActionIssue(string Code, string Message);

/// <summary>C1 手动触发预检结果</summary>
public sealed record TriggerJobPrecheckVo(
    bool CanProceed,
    IReadOnlyList<JobActionIssue> Issues,
    string? TaskDisplayName,
    DateTimeOffset? NextFireTime);

/// <summary>C2 暂停/恢复预检结果</summary>
public sealed record JobTargetPrecheckVo(
    bool CanProceed,
    IReadOnlyList<JobActionIssue> Issues,
    string? TaskDisplayName,
    string? TriggerState,
    bool Scheduled);

/// <summary>C3/C4 任务变更预检结果</summary>
public sealed record JobMutationPrecheckVo(
    bool CanProceed,
    IReadOnlyList<JobActionIssue> Issues,
    IReadOnlyList<string> ChangedFields,
    IReadOnlyList<DateTimeOffset> NextFireTimes);

/// <summary>失败异常聚类项（归一化首行，去除数字/路径/引号内容）</summary>
public sealed record JobExceptionClusterVo(
    string ExceptionType,
    string FirstLine,
    int Count,
    DateTimeOffset? LastSeen);

/// <summary>失败时间线项（最近失败时刻与异常摘要）</summary>
public sealed record JobFailureTimelineItemVo(
    DateTimeOffset? OccurredAt,
    string? ExceptionSummary);

/// <summary>A4 失败诊断结果（客观指标 + 规则命中，不含根因断言）</summary>
public sealed record JobDiagnosisVo(
    string JobName,
    string? Group,
    int Hours,
    int Executions,
    int Success,
    int Failed,
    double FailureRate,
    DateTimeOffset? FirstFailureAt,
    DateTimeOffset? LastFailureAt,
    DateTimeOffset? LastSuccessAt,
    IReadOnlyList<JobFailureTimelineItemVo> FailureTimeline,
    IReadOnlyList<JobExceptionClusterVo> ExceptionClusters,
    int MisfireCount,
    DateTimeOffset? MisfireLastAt,
    IReadOnlyList<string> HintRules);

/// <summary>A5 单次执行详情（异常全文分段，支持续读）</summary>
public sealed record JobExecutionDetailVo(
    long JobLogId,
    string? JobName,
    string? JobDisplayName,
    string? JobParams,
    string? Status,
    string? JobMessage,
    string? ExceptionInfo,
    DateTime? StartTime,
    DateTime? StopTime,
    long CostTime,
    string? LogType,
    int NextOffset,
    bool Truncated);

/// <summary>B4 调度配置快照</summary>
public sealed record SchedulerConfigSnapshotVo(
    bool UseAdoStore,
    bool Manageable,
    string InstanceRegistry,
    string InstanceId,
    string SchedulerName,
    string TablePrefix,
    string InstanceRole,
    string DeploymentProfile,
    string BroadcastMode);
