using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>
/// 工作流 AI 执行层端口（docs/PRD/工作流AI工具与智能体改造方案.md）：
/// 只读发现能力（可发起流程 / 表单字段 / 待办 / 待办详情 / 流程进度）经此端口暴露给 AI 适配器，
/// 实现位于 Workflow 模块，内部复用既有授权端口与参与人守卫；提案写能力在后续阶段并入同一端口。
/// </summary>
public interface IWorkflowAiToolFacade
{
    /// <summary>工作流模块已装配且可用（模块裁剪时为 false，AI 侧不登记工具）</summary>
    bool Available { get; }

    /// <summary>查询当前用户可发起的流程（已发布、激活、在发起范围内）</summary>
    Task<IReadOnlyList<WorkflowStartableProcessDto>> GetStartableProcessesAsync(string? keyword, int limit,
        CancellationToken ct = default);

    /// <summary>获取某流程发起表单的字段结构；流程不可发起或未绑定在线表单时返回 null</summary>
    Task<WorkflowFormSchemaDto?> GetFormSchemaAsync(string? flowCode, long? definitionId,
        CancellationToken ct = default);

    /// <summary>分页查询当前用户待办（轻量摘要，不含表单与大字段）</summary>
    Task<WorkflowTaskPageDto> GetPendingTasksAsync(string? keyword, int page, int pageSize,
        CancellationToken ct = default);

    /// <summary>待办详情：taskId 命中唯一时给完整上下文，businessId 多命中时给候选摘要</summary>
    Task<WorkflowTaskDetailResultDto?> GetTaskDetailAsync(long? taskId, string? businessId,
        CancellationToken ct = default);

    /// <summary>按业务单号查流程进度轨迹；越权与不存在同语义返回 null</summary>
    Task<WorkflowProgressDto?> GetProgressAsync(string businessId, CancellationToken ct = default);

    /// <summary>
    /// 发起提案预检：只做发起授权与表单可代填性/取值合法性校验并产出待确认载荷，
    /// <see cref="WorkflowStartProposalResult.CanProceed"/> 为 false 时不生成提案（ Issues 给出错误码）。
    /// </summary>
    Task<WorkflowStartProposalResult> CreateStartProposalAsync(WorkflowStartProposalRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 审批提案预检：只做任务归属、动作与目标节点校验并产出待确认载荷，
    /// <see cref="WorkflowCompleteProposalResult.CanProceed"/> 为 false 时不生成提案（Issues 给出错误码）。
    /// </summary>
    Task<WorkflowCompleteProposalResult> CreateCompleteProposalAsync(WorkflowCompleteProposalRequest request,
        CancellationToken ct = default);
}

/// <summary>可发起流程摘要。</summary>
public sealed record WorkflowStartableProcessDto(
    [property: JsonPropertyName("flowCode")] string FlowCode,
    [property: JsonPropertyName("definitionId")] long DefinitionId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("categoryName")] string? CategoryName,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("formRequired")] bool FormRequired,
    [property: JsonPropertyName("formFieldCount")] int FormFieldCount);

/// <summary>单字段结构（模型据此生成填充值）。</summary>
public sealed record WorkflowFormFieldSchemaDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("required")] bool Required,
    [property: JsonPropertyName("options")] IReadOnlyList<WorkflowFieldOption>? Options,
    [property: JsonPropertyName("readonly")] bool Readonly,
    [property: JsonPropertyName("hidden")] bool Hidden);

/// <summary>发起表单结构。</summary>
public sealed record WorkflowFormSchemaDto(
    [property: JsonPropertyName("flowCode")] string FlowCode,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("fields")] IReadOnlyList<WorkflowFormFieldSchemaDto> Fields,
    [property: JsonPropertyName("hint")] string? Hint);

/// <summary>待办摘要。</summary>
public sealed record WorkflowPendingTaskDto(
    [property: JsonPropertyName("taskId")] long TaskId,
    [property: JsonPropertyName("flowName")] string? FlowName,
    [property: JsonPropertyName("nodeName")] string? NodeName,
    [property: JsonPropertyName("businessCode")] string? BusinessCode,
    [property: JsonPropertyName("businessTitle")] string? BusinessTitle,
    [property: JsonPropertyName("sponsorName")] string? SponsorName,
    [property: JsonPropertyName("nodeArriveTime")] DateTime? NodeArriveTime,
    [property: JsonPropertyName("staySeconds")] long StaySeconds);

/// <summary>待办分页。</summary>
public sealed record WorkflowTaskPageDto(
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("items")] IReadOnlyList<WorkflowPendingTaskDto> Items);

/// <summary>审批历史条目。</summary>
public sealed record WorkflowTaskHistoryDto(
    [property: JsonPropertyName("node")] string? Node,
    [property: JsonPropertyName("userName")] string? UserName,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("comment")] string? Comment,
    [property: JsonPropertyName("time")] DateTime? Time);

/// <summary>候选下一节点。</summary>
public sealed record WorkflowNextNodeDto(
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("name")] string? Name);

/// <summary>待办完整上下文。</summary>
public sealed record WorkflowTaskDetailDto(
    [property: JsonPropertyName("taskId")] long TaskId,
    [property: JsonPropertyName("flowName")] string? FlowName,
    [property: JsonPropertyName("nodeName")] string? NodeName,
    [property: JsonPropertyName("formSnapshot")] string? FormSnapshot,
    [property: JsonPropertyName("history")] IReadOnlyList<WorkflowTaskHistoryDto> History,
    [property: JsonPropertyName("nextNodes")] IReadOnlyList<WorkflowNextNodeDto> NextNodes);

/// <summary>待办候选摘要（businessId 命中多条时返回，不猜）。</summary>
public sealed record WorkflowTaskCandidateDto(
    [property: JsonPropertyName("taskId")] long TaskId,
    [property: JsonPropertyName("flowName")] string? FlowName,
    [property: JsonPropertyName("nodeName")] string? NodeName,
    [property: JsonPropertyName("businessTitle")] string? BusinessTitle);

/// <summary>待办详情结果：命中唯一时 Detail 非空，多命中时候选列表非空。</summary>
public sealed record WorkflowTaskDetailResultDto(
    [property: JsonPropertyName("detail")] WorkflowTaskDetailDto? Detail,
    [property: JsonPropertyName("candidates")] IReadOnlyList<WorkflowTaskCandidateDto> Candidates);

/// <summary>流程进度节点。</summary>
public sealed record WorkflowProgressNodeDto(
    [property: JsonPropertyName("nodeCode")] string? NodeCode,
    [property: JsonPropertyName("nodeName")] string? NodeName,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("handlerName")] string? HandlerName,
    [property: JsonPropertyName("arriveTime")] DateTime? ArriveTime,
    [property: JsonPropertyName("finishTime")] DateTime? FinishTime);

/// <summary>流程进度轨迹。</summary>
public sealed record WorkflowProgressDto(
    [property: JsonPropertyName("instanceId")] long InstanceId,
    [property: JsonPropertyName("flowName")] string? FlowName,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("currentNode")] string? CurrentNodeName,
    [property: JsonPropertyName("nodes")] IReadOnlyList<WorkflowProgressNodeDto> Nodes);
