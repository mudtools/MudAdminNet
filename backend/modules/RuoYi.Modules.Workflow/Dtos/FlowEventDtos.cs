namespace RuoYi.Modules.Workflow.Dtos;

/// <summary>事件等待记录视图（flow_event_wait；对齐源 FlowEventWaitVo）</summary>
public class FlowEventWaitVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long? DefinitionId { get; set; }

    /// <summary>流程名称（按定义装配）</summary>
    public string? FlowName { get; set; }

    /// <summary>流程实例id（定时启动事件为空）</summary>
    public long? InstanceId { get; set; }

    /// <summary>业务流程主键（按实例装配）</summary>
    public string? BusinessId { get; set; }

    /// <summary>事件节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>事件类型</summary>
    public string? EventType { get; set; }

    /// <summary>事件类型文案</summary>
    public string? EventTypeName { get; set; }

    /// <summary>事件名称</summary>
    public string? EventName { get; set; }

    /// <summary>关联待办任务id</summary>
    public long? AttachedTaskId { get; set; }

    /// <summary>触发策略类型</summary>
    public string? TriggerType { get; set; }

    /// <summary>触发策略配置</summary>
    public string? TriggerInterval { get; set; }

    /// <summary>下次触发时间</summary>
    public DateTime? NextTriggerAt { get; set; }

    /// <summary>触发时区</summary>
    public string? Timezone { get; set; }

    /// <summary>已触发次数</summary>
    public int? RepeatCount { get; set; }

    /// <summary>最大触发次数</summary>
    public int? MaxRepeatCount { get; set; }

    /// <summary>等待状态</summary>
    public string? Status { get; set; }

    /// <summary>等待状态文案</summary>
    public string? StatusName { get; set; }

    /// <summary>已重试次数</summary>
    public int? RetryCount { get; set; }

    /// <summary>最大重试次数</summary>
    public int? MaxRetryCount { get; set; }

    /// <summary>下次重试时间</summary>
    public DateTime? RetryAt { get; set; }

    /// <summary>载荷</summary>
    public string? Payload { get; set; }

    /// <summary>最近失败原因</summary>
    public string? LastError { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>定时扫描开关是否开启（关闭时等待行仍生成但不会自动触发）</summary>
    public bool TimerEnabled { get; set; } = true;
}

/// <summary>
/// 事件等待记录查询条件（对应源 FlowEventWaitBo）：
/// 多值条件取「或」、不同条件之间取「且」；事件类型留空时按 <see cref="TimerOnly"/> 取默认范围。
/// </summary>
public class FlowEventWaitBo
{
    /// <summary>等待状态多选（WAITING/RETRY/RUNNING/DEAD/CANCELLED），逗号分隔，留空不限</summary>
    public string? Statuses { get; set; }

    /// <summary>事件类型多选（TIMER_START/TIMER_CATCH/TIMER_BOUNDARY…），逗号分隔</summary>
    public string? EventTypes { get; set; }

    /// <summary>是否只查定时类事件（默认 true）</summary>
    public bool TimerOnly { get; set; } = true;

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>业务流程主键</summary>
    public string? BusinessId { get; set; }

    /// <summary>事件节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>事件名称（消息名/错误码）</summary>
    public string? EventName { get; set; }

    /// <summary>下次触发时间下界</summary>
    public DateTime? NextTriggerAtFrom { get; set; }

    /// <summary>下次触发时间上界</summary>
    public DateTime? NextTriggerAtTo { get; set; }
}

/// <summary>定时启动任务手动补发入参（对应源 FlowTimerTriggerBo）</summary>
public class FlowTimerTriggerBo
{
    /// <summary>事件等待记录主键</summary>
    public long? WaitId { get; set; }

    /// <summary>业务主键，留空时按 T{waitId}_{计划时间} 生成</summary>
    public string? BusinessId { get; set; }

    /// <summary>额外流程变量（合并到节点默认变量之后）</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}

/// <summary>消息投递入参（按实例 id 或业务 id 定位实例）</summary>
public class FlowEventMessageBo
{
    /// <summary>流程实例id</summary>
    public long? InstanceId { get; set; }

    /// <summary>业务id（与实例 id 二选一）</summary>
    public string? BusinessId { get; set; }

    /// <summary>消息载荷（写入等待行，供业务解析）</summary>
    public string? Payload { get; set; }
}
