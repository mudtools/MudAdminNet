using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 事件等待记录展示文案与查询范围（对应源 FlwEventWaitServiceImpl 的 EVENT_TYPE_NAMES / STATUS_NAMES 静态表）。
/// 文案只服务运维查询页，不参与引擎判定。
/// </summary>
public static class WorkflowEventNames
{
    private static readonly Dictionary<string, string> EventTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorkflowEventType.MessageStart] = "消息启动",
        [WorkflowEventType.TimerStart] = "定时启动",
        [WorkflowEventType.TimerCatch] = "定时捕获",
        [WorkflowEventType.MessageCatch] = "消息捕获",
        [WorkflowEventType.MessageThrow] = "消息抛出",
        [WorkflowEventType.TimerBoundary] = "定时边界",
        [WorkflowEventType.TimerTask] = "任务超时",
        [WorkflowEventType.MessageBoundary] = "消息边界",
        [WorkflowEventType.TerminateEnd] = "终止结束",
        [WorkflowEventType.MessageEnd] = "消息结束",
        [WorkflowEventType.ErrorCatch] = "错误捕获",
        [WorkflowEventType.ErrorBoundary] = "错误边界"
    };

    private static readonly Dictionary<string, string> StatusNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorkflowEventWaitStatus.Waiting] = "待触发",
        [WorkflowEventWaitStatus.Retry] = "重试中",
        [WorkflowEventWaitStatus.Running] = "执行中",
        [WorkflowEventWaitStatus.Cancelled] = "已取消",
        [WorkflowEventWaitStatus.Dead] = "已死"
    };

    /// <summary>定时类事件（timerOnly 默认范围）</summary>
    public static readonly string[] TimerEventTypes =
        [WorkflowEventType.TimerStart, WorkflowEventType.TimerCatch, WorkflowEventType.TimerBoundary,
         WorkflowEventType.TimerTask];

    /// <summary>汇总接口输出的状态键（顺序即前端展示顺序）</summary>
    public static readonly string[] SummaryStatuses =
    [
        WorkflowEventWaitStatus.Waiting,
        WorkflowEventWaitStatus.Retry,
        WorkflowEventWaitStatus.Running,
        WorkflowEventWaitStatus.Dead,
        WorkflowEventWaitStatus.Cancelled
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
