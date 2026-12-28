using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 工具显示名（文档时间线/阶段帧用）：未登记的工具回退为工具名本身，
/// 避免新增工具时因漏登记导致前端出现空白文案。
/// </summary>
public static class AiToolDisplayNames
{
    private static readonly Dictionary<string, string> Names =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AiToolCatalog.CurrentUserToolName] = "当前用户信息",
            [AiToolCatalog.ServerTimeToolName] = "服务器时间",
            [AiToolCatalog.DepartmentTreeToolName] = "部门查询",
            [AiToolCatalog.SearchUsersToolName] = "用户搜索",
            [AiToolCatalog.DictItemsToolName] = "字典查询",
            [AiToolCatalog.SaveMemoryToolName] = "记忆保存",
            [AiToolCatalog.SearchMemoryToolName] = "记忆检索",
            [AiToolCatalog.UpdateMemoryToolName] = "记忆更正",
            [AiToolCatalog.DeleteMemoryToolName] = "记忆遗忘",
            [AiToolCatalog.ParseRemoteFileToolName] = "远程文件解析",
            [AiToolCatalog.SearchDocumentsToolName] = "文档检索",
            [AiToolCatalog.ReadDocumentToolName] = "文档读取",
            [AiToolCatalog.ListDocumentCategoriesToolName] = "文档分类",
            [AiToolCatalog.ProposeDocumentToolName] = "文档提案",
            [AiToolCatalog.DiscoverStartableProcessesToolName] = "可发起流程",
            [AiToolCatalog.GetProcessFormFieldsToolName] = "流程表单字段",
            [AiToolCatalog.QueryPendingTasksToolName] = "待办查询",
            [AiToolCatalog.QueryTaskDetailToolName] = "待办详情",
            [AiToolCatalog.QueryProcessProgressToolName] = "流程进度",
            [AiToolCatalog.StartProcessProposalToolName] = "发起流程提案",
            [AiToolCatalog.CompleteTaskProposalToolName] = "待办审批提案",
            [AiToolCatalog.GetSchedulingOverviewToolName] = "调度概览",
            [AiToolCatalog.QueryJobListToolName] = "任务清单",
            [AiToolCatalog.QueryJobLogsToolName] = "执行日志",
            [AiToolCatalog.DiagnoseJobFailureToolName] = "失败诊断",
            [AiToolCatalog.GetJobExecutionDetailToolName] = "执行详情",
            [AiToolCatalog.ListJobInstancesToolName] = "执行端实例",
            [AiToolCatalog.QueryMisfireRecordsToolName] = "misfire 记录",
            [AiToolCatalog.ListJobExecutorsToolName] = "执行器目录",
            [AiToolCatalog.GetCustomJobDefinitionToolName] = "任务定义",
            [AiToolCatalog.ExplainTriggerPlanToolName] = "触发计划解释",
            [AiToolCatalog.CheckSchedulerConfigToolName] = "调度配置",
            [AiToolCatalog.ProposeTriggerJobToolName] = "触发任务提案",
            [AiToolCatalog.ProposePauseJobToolName] = "暂停任务提案",
            [AiToolCatalog.ProposeResumeJobToolName] = "恢复任务提案",
            [AiToolCatalog.ProposeAddCustomJobToolName] = "新建任务提案",
            [AiToolCatalog.ProposeUpdateCustomJobToolName] = "修改任务提案",
            [AiToolCatalog.SearchKnowledgeToolName] = "知识检索",
            [AiToolCatalog.ReadChunkToolName] = "知识精读",
            [AiToolCatalog.ListDocumentsToolName] = "知识文档清单",
            [AiToolCatalog.NavigateTreeToolName] = "知识结构导航",
            [AiToolCatalog.GraphExploreToolName] = "知识图谱遍历",
            [AiToolCatalog.TraverseOntologyToolName] = "知识本体检索",
            [AiToolCatalog.GrepChunksToolName] = "知识全文定位",
            [AiToolCatalog.SearchMetadataToolName] = "知识元数据筛选",
            [AiToolCatalog.WebSearchToolName] = "联网搜索",
            [AiToolCatalog.WebFetchToolName] = "网页抓取",
            [AiToolCatalog.QuerySqlToolName] = "SQL 问数",
            [AiToolCatalog.ExecuteCodeToolName] = "代码执行",
        };

    /// <summary>取工具显示名；未登记时回退为工具名。</summary>
    public static string Resolve(string? name)
        => !string.IsNullOrWhiteSpace(name) && Names.TryGetValue(name, out var display) ? display : name ?? "工具";
}
