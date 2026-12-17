namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 提案种类（前端据此渲染不同确认卡片，确认端点据此分流权限与执行器）。
/// </summary>
public static class AiPendingActionKinds
{
    /// <summary>文档生成提案</summary>
    public const string Document = "document";

    /// <summary>工作流发起提案</summary>
    public const string WorkflowStart = "workflow_start";

    /// <summary>工作流审批提案</summary>
    public const string WorkflowComplete = "workflow_complete";

    /// <summary>调度任务手动触发提案</summary>
    public const string SchedulingTrigger = "scheduling_trigger";

    /// <summary>调度任务暂停提案</summary>
    public const string SchedulingPause = "scheduling_pause";

    /// <summary>调度任务恢复提案</summary>
    public const string SchedulingResume = "scheduling_resume";

    /// <summary>新建自定义定时任务提案</summary>
    public const string SchedulingAddJob = "scheduling_add_job";

    /// <summary>修改自定义定时任务提案</summary>
    public const string SchedulingUpdateJob = "scheduling_update_job";
}
