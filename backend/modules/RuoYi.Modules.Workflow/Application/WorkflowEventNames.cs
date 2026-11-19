using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 事件等待记录展示文案与查询范围（对应源 FlwEventWaitServiceImpl 的 EVENT_TYPE_NAMES / STATUS_NAMES 静态表）。
/// 文案只服务运维查询页，不参与引擎判定。
/// </summary>
public static class WorkflowEventNames
{
    private static readonly Dictionary<string, string> EventTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorkflowEventType.MESSAGE_START] = "消息启动",
        [WorkflowEventType.TIMER_START] = "定时启动",
        [WorkflowEventType.TIMER_CATCH] = "定时捕获",
        [WorkflowEventType.MESSAGE_CATCH] = "消息捕获",
        [WorkflowEventType.MESSAGE_THROW] = "消息抛出",
        [WorkflowEventType.TIMER_BOUNDARY] = "定时边界",
        [WorkflowEventType.TIMER_TASK] = "任务超时",
        [WorkflowEventType.MESSAGE_BOUNDARY] = "消息边界",
        [WorkflowEventType.TERMINATE_END] = "终止结束",
        [WorkflowEventType.MESSAGE_END] = "消息结束",
        [WorkflowEventType.ERROR_CATCH] = "错误捕获",
        [WorkflowEventType.ERROR_BOUNDARY] = "错误边界"
    };

    private static readonly Dictionary<string, string> StatusNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorkflowEventWaitStatus.WAITING] = "待触发",
        [WorkflowEventWaitStatus.RETRY] = "重试中",
        [WorkflowEventWaitStatus.RUNNING] = "执行中",
        [WorkflowEventWaitStatus.CANCELLED] = "已取消",
        [WorkflowEventWaitStatus.DEAD] = "已死"
    };

    /// <summary>定时类事件（timerOnly 默认范围）</summary>
    public static readonly string[] TimerEventTypes =
        [WorkflowEventType.TIMER_START, WorkflowEventType.TIMER_CATCH, WorkflowEventType.TIMER_BOUNDARY,
         WorkflowEventType.TIMER_TASK];

    /// <summary>汇总接口输出的状态键（顺序即前端展示顺序）</summary>
    public static readonly string[] SummaryStatuses =
    [
        WorkflowEventWaitStatus.WAITING,
        WorkflowEventWaitStatus.RETRY,
        WorkflowEventWaitStatus.RUNNING,
        WorkflowEventWaitStatus.DEAD,
        WorkflowEventWaitStatus.CANCELLED
    ];

    /// <summary>事件类型文案（未收录时回显原值）</summary>
    public static string EventTypeName(string? eventType)
        => string.IsNullOrWhiteSpace(eventType)
            ? string.Empty
            : EventTypeNames.GetValueOrDefault(eventType, eventType);

    /// <summary>等待状态文案（未收录时回显原值）</summary>
    public static string StatusName(string? status)
        => string.IsNullOrWhiteSpace(status) ? string.Empty : StatusNames.GetValueOrDefault(status, status);

    /// <summary>逗号分隔多值解析（去空、去重、忽略大小写）</summary>
    public static IReadOnlyList<string> ParseCsv(string? csv)
        => string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
}
