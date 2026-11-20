namespace RuoYi.Api.Contracts.Dtos.Monitor;

/// <summary>调度任务信息（Quartz 管理 API 响应体，/monitor/job/list）</summary>
public sealed record JobInfoVo(
    string Name,
    string Group,
    string Executor,
    string? Description,
    int MaxRetryTimes,
    int RetryInterval,
    bool Scheduled);

/// <summary>触发任务请求体（对齐源端任务参数 jobParams/jobArgs.wfContext）</summary>
public sealed record TriggerJobRequest(string? Name, string? JobParams, string? WfContext);

/// <summary>暂停/恢复分组请求体（默认 ruoyi 组）</summary>
public sealed record JobGroupRequest(string Group = "ruoyi");

/// <summary>调度执行日志视图对象（sys_job_log；RuoYiJob 执行终态）</summary>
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
    long CostTime);

/// <summary>调度执行日志查询对象（jobName 模糊、status 等值；时间区间走 params[beginTime/endTime]）</summary>
public class SysJobLogBo
{
    /// <summary>任务名（模糊）</summary>
    public string? JobName { get; set; }

    /// <summary>执行状态（0成功 1失败）</summary>
    public string? Status { get; set; }
}