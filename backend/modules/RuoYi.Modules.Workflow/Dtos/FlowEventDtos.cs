namespace RuoYi.Modules.Workflow.Dtos;

/// <summary>事件等待记录视图（flow_event_wait）</summary>
public class FlowEventWaitVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long? DefinitionId { get; set; }

    /// <summary>流程实例id</summary>
    public long? InstanceId { get; set; }

    /// <summary>事件节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>事件类型</summary>
    public string? EventType { get; set; }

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

    /// <summary>已触发次数</summary>
    public int? RepeatCount { get; set; }

    /// <summary>最大触发次数</summary>
    public int? MaxRepeatCount { get; set; }

    /// <summary>等待状态</summary>
    public string? Status { get; set; }

    /// <summary>载荷</summary>
    public string? Payload { get; set; }

    /// <summary>最近失败原因</summary>
    public string? LastError { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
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
