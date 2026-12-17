namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 调度中心 AI 工具名常量（单一来源）：AI 适配器登记、提案执行器 ToolKey 与权限映射共用，
/// 避免跨程序集各拼一次字面量导致授权/路由失配。
/// </summary>
public static class AiSchedulingToolNames
{
    /// <summary>调度概览（A1）</summary>
    public const string GetSchedulingOverview = "get_scheduling_overview";

    /// <summary>任务清单（A2）</summary>
    public const string QueryJobList = "query_job_list";

    /// <summary>执行历史分页（A3）</summary>
    public const string QueryJobLogs = "query_job_logs";

    /// <summary>失败诊断（A4）</summary>
    public const string DiagnoseJobFailure = "diagnose_job_failure";

    /// <summary>单次执行详情（A5）</summary>
    public const string GetJobExecutionDetail = "get_job_execution_detail";

    /// <summary>执行端实例（A6）</summary>
    public const string ListJobInstances = "list_job_instances";

    /// <summary>misfire 记录（A7）</summary>
    public const string QueryMisfireRecords = "query_misfire_records";

    /// <summary>可调度执行器目录（B1）</summary>
    public const string ListJobExecutors = "list_job_executors";

    /// <summary>自定义任务定义（B2）</summary>
    public const string GetCustomJobDefinition = "get_custom_job_definition";

    /// <summary>触发计划解释（B3）</summary>
    public const string ExplainTriggerPlan = "explain_trigger_plan";

    /// <summary>调度配置快照（B4）</summary>
    public const string CheckSchedulerConfig = "check_scheduler_config";

    /// <summary>手动触发提案（C1）</summary>
    public const string ProposeTriggerJob = "propose_trigger_job";

    /// <summary>暂停提案（C2）</summary>
    public const string ProposePauseJob = "propose_pause_job";

    /// <summary>恢复提案（C2）</summary>
    public const string ProposeResumeJob = "propose_resume_job";

    /// <summary>新建自定义任务提案（C3）</summary>
    public const string ProposeAddCustomJob = "propose_add_custom_job";

    /// <summary>修改自定义任务提案（C4）</summary>
    public const string ProposeUpdateCustomJob = "propose_update_custom_job";
}
