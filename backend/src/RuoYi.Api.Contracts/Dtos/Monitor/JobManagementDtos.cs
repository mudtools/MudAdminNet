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