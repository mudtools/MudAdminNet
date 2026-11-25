namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>事件类型（flow_event_wait.event_type，对齐 BPMN 事件与表注释）</summary>
public static class WorkflowEventType
{
    /// <summary>消息启动事件</summary>
    public const string MessageStart = "MESSAGE_START";

    /// <summary>定时启动事件</summary>
    public const string TimerStart = "TIMER_START";

    /// <summary>定时捕获（实例等待到点自动流转）</summary>
    public const string TimerCatch = "TIMER_CATCH";

    /// <summary>消息捕获（实例等待消息唤醒）</summary>
    public const string MessageCatch = "MESSAGE_CATCH";

    /// <summary>消息抛出</summary>
    public const string MessageThrow = "MESSAGE_THROW";

    /// <summary>定时边界</summary>
    public const string TimerBoundary = "TIMER_BOUNDARY";

    /// <summary>
    /// 任务超时（超时自动审批）：挂接到待办任务，到点后由系统以 AUTO_PASS 自动通过并沿 PASS 跳转继续流转。
    /// 源端由应用侧 create 监听器 + 外部调度实现，本端以等待行统一承载（节点 ext 配置 timeout）。
    /// </summary>
    public const string TimerTask = "TIMER_TASK";

    /// <summary>消息边界</summary>
    public const string MessageBoundary = "MESSAGE_BOUNDARY";

    /// <summary>错误捕获</summary>
    public const string ErrorCatch = "ERROR_CATCH";

    /// <summary>错误边界</summary>
    public const string ErrorBoundary = "ERROR_BOUNDARY";

    /// <summary>终止结束</summary>
    public const string TerminateEnd = "TERMINATE_END";

    /// <summary>消息结束</summary>
    public const string MessageEnd = "MESSAGE_END";
}

/// <summary>等待状态（flow_event_wait.status）</summary>
public static class WorkflowEventWaitStatus
{
    /// <summary>等待中</summary>
    public const string Waiting = "WAITING";

    /// <summary>执行中（已被抢占）</summary>
    public const string Running = "RUNNING";

    /// <summary>已取消</summary>
    public const string Cancelled = "CANCELLED";

    /// <summary>待重试</summary>
    public const string Retry = "RETRY";

    /// <summary>已终结（失败或完成）</summary>
    public const string Dead = "DEAD";
}

/// <summary>触发策略类型（flow_event_wait.trigger_type）</summary>
public static class WorkflowEventTriggerType
{
    /// <summary>相对时长（如 PT5M / P1D）</summary>
    public const string After = "AFTER";

    /// <summary>固定间隔重复（如 R3/PT10M，次数取 max_repeat_count）</summary>
    public const string Fixed = "FIXED";

    /// <summary>绝对时间点（yyyy-MM-dd HH:mm:ss）</summary>
    public const string PointInTime = "POINT_IN_TIME";

    /// <summary>任务超时提前提醒（TIMER_TASK 专用：到点提醒办理人后消耗本行，不流转）</summary>
    public const string Remind = "REMIND";
}

/// <summary>
/// 事件等待记录（flow_event_wait）：定时/消息事件的持久化等待行。
/// 表结构由显式映射经 CodeFirst 自动同步（status + next_trigger_at + id、status + retry_at + id 两组索引），
/// 供定时扫描与消息投递按状态批量抢占。
/// </summary>
public class FlowEventWait : EntityBase
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id（定时启动事件必须有）</summary>
    public long? DefinitionId { get; set; }

    /// <summary>流程实例id（实例等待事件必须有）</summary>
    public long? InstanceId { get; set; }

    /// <summary>事件节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>事件类型</summary>
    public string EventType { get; set; } = WorkflowEventType.TimerCatch;

    /// <summary>事件名称（消息事件使用）</summary>
    public string? EventName { get; set; }

    /// <summary>边界事件关联的待办任务id</summary>
    public long? AttachedTaskId { get; set; }

    /// <summary>触发策略类型（AFTER/FIXED/POINT_IN_TIME）</summary>
    public string? TriggerType { get; set; }

    /// <summary>触发策略原始配置</summary>
    public string? TriggerInterval { get; set; }

    /// <summary>下次触发时间</summary>
    public DateTime? NextTriggerAt { get; set; }

    /// <summary>时区</summary>
    public string? Timezone { get; set; }

    /// <summary>已触发次数</summary>
    public int? RepeatCount { get; set; }

    /// <summary>最大触发次数</summary>
    public int? MaxRepeatCount { get; set; }

    /// <summary>等待状态</summary>
    public string Status { get; set; } = WorkflowEventWaitStatus.Waiting;

    /// <summary>已重试次数</summary>
    public int? RetryCount { get; set; }

    /// <summary>最大重试次数</summary>
    public int? MaxRetryCount { get; set; }

    /// <summary>下次重试时间</summary>
    public DateTime? RetryAt { get; set; }

    /// <summary>抢占持有者标识</summary>
    public string? LockOwner { get; set; }

    /// <summary>抢占租约到期时间</summary>
    public DateTime? LockUntil { get; set; }

    /// <summary>乐观锁版本号</summary>
    public int? Version { get; set; } = 1;

    /// <summary>消息事件接收的业务载荷</summary>
    public string? Payload { get; set; }

    /// <summary>最近一次失败原因摘要</summary>
    public string? LastError { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标志</summary>
    public string? DelFlag { get; set; } = "0";
}
