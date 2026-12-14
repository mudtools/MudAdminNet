using MudAdmin.Api.Contracts.Workflow;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>当前用户可发起流程（AI 发现层 T1）。</summary>
public sealed record GetWorkflowStartableProcessesQuery(string? Keyword, int Limit)
    : IQuery<IReadOnlyList<WorkflowStartableProcessDto>>;

/// <summary>发起表单字段结构（AI 发现层 T2）。</summary>
public sealed record GetWorkflowFormSchemaQuery(string? FlowCode, long? DefinitionId)
    : IQuery<WorkflowFormSchemaDto?>;

/// <summary>
/// 按业务单号精确匹配当前用户待办（AI 发现层 T4）：
/// 仅用于「businessId 命中多条」时给模型候选摘要，避免用关键字模糊搜索误配标题。
/// </summary>
public sealed record GetWorkflowPendingTaskCandidatesQuery(string BusinessId)
    : IQuery<IReadOnlyList<WorkflowTaskCandidateDto>>;
