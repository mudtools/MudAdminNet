namespace MudAdmin.Ai;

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
        };

    /// <summary>取工具显示名；未登记时回退为工具名。</summary>
    public static string Resolve(string? name)
        => !string.IsNullOrWhiteSpace(name) && Names.TryGetValue(name, out var display) ? display : name ?? "工具";
}
