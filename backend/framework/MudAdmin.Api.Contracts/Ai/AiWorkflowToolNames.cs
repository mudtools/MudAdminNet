namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 工作流 AI 工具名常量：AI 适配器（目录登记）与 Workflow 模块（执行器 ToolKey）共用同一来源，
/// 避免跨程序集重复字面量导致提案路由失配。工具名一经授予角色即为稳定契约。
/// </summary>
public static class AiWorkflowToolNames
{
    /// <summary>可发起流程发现</summary>
    public const string DiscoverStartableProcesses = "discover_startable_processes";

    /// <summary>发起表单字段结构</summary>
    public const string GetProcessFormFields = "get_process_form_fields";

    /// <summary>当前用户待办分页</summary>
    public const string QueryPendingTasks = "query_pending_tasks";

    /// <summary>待办完整上下文</summary>
    public const string QueryTaskDetail = "query_task_detail";

    /// <summary>按业务单号查流程进度</summary>
    public const string QueryProcessProgress = "query_process_progress";

    /// <summary>发起流程提案（提议 + 确认两阶段）</summary>
    public const string StartProcessProposal = "start_process_proposal";

    /// <summary>待办审批提案（提议 + 确认两阶段）</summary>
    public const string CompleteTaskProposal = "complete_task_proposal";
}
