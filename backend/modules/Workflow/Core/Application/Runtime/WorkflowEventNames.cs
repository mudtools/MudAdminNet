using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>
/// 事件等待记录查询范围与汇总口径（仅枚举值与解析，不承载展示文案）。
/// </summary>
public static class WorkflowEventNames
{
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

    /// <summary>逗号分隔多值解析（去空、去重、忽略大小写）</summary>
    public static IReadOnlyList<string> ParseCsv(string? csv)
        => string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
}
