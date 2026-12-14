namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>
/// 工作流权限码字面量：模块校验、AI 提案工具登记与确认端点授权分流共用同一组常量，
/// 避免同一权限在三处各写一次字符串导致口径漂移。
/// </summary>
public static class WorkflowPermissionCodes
{
    /// <summary>发起流程（对话发起提案的确认权限）</summary>
    public const string TaskStart = "workflow:task:start";

    /// <summary>查看待办（对话审批提案的确认权限）</summary>
    public const string TaskList = "workflow:task:list";
}
