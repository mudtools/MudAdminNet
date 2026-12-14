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
}
