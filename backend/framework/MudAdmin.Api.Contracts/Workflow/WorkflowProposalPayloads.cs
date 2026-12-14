using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>
/// 工作流提案载荷与请求/结果契约（docs/PRD/工作流AI工具与智能体改造方案.md）：
/// 提案创建侧（AI 适配器）与执行侧（模块执行器）共用同一组 DTO 与序列化口径。
/// </summary>

/// <summary>变量取值出处：模型必须从用户本轮原话中摘录片段，随卡片供核对。</summary>
public sealed record WorkflowVariableSource(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("quote")] string Quote);

/// <summary>
/// 发起流程提案载荷：<see cref="BusinessId"/> / <see cref="ExpectedRevision"/> 由服务端写入，
/// 模型不得传入；在线表单走 <see cref="FormData"/> + <see cref="DefinitionId"/>，
/// 无表单或业务表单走 <see cref="Variables"/> + <see cref="FlowCode"/>。
/// </summary>
public sealed record WorkflowStartActionPayload(
    [property: JsonPropertyName("flowCode")] string FlowCode,
    [property: JsonPropertyName("definitionId")] long? DefinitionId,
    [property: JsonPropertyName("expectedRevision")] string? ExpectedRevision,
    [property: JsonPropertyName("businessId")] string BusinessId,
    [property: JsonPropertyName("businessCode")] string? BusinessCode,
    [property: JsonPropertyName("businessTitle")] string? BusinessTitle,
    [property: JsonPropertyName("variables")] IReadOnlyDictionary<string, object?> Variables,
    [property: JsonPropertyName("formData")] IReadOnlyDictionary<string, object?>? FormData,
    [property: JsonPropertyName("variableSources")] IReadOnlyList<WorkflowVariableSource> VariableSources,
    [property: JsonPropertyName("startOnline")] bool StartOnline);

/// <summary>
/// 载荷序列化口径：写入端（AI 适配器）与读取端（确认命令/执行器）必须共用同一组选项。
/// </summary>
public static class WorkflowStartPayload
{
    /// <summary>统一 JSON 选项（Web 默认：camelCase + 忽略大小写）</summary>
    public static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    /// <summary>序列化为持久化载荷</summary>
    public static string Serialize(WorkflowStartActionPayload payload)
        => JsonSerializer.Serialize(payload, SerializerOptions);

    /// <summary>反序列化载荷；内容损坏返回 null（由调用方给出可读错误）</summary>
    public static WorkflowStartActionPayload? Deserialize(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WorkflowStartActionPayload>(payloadJson, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>发起提案预检请求（只含模型给出的业务内容）。</summary>
public sealed record WorkflowStartProposalRequest(
    string? FlowCode,
    long? DefinitionId,
    IReadOnlyDictionary<string, object?>? Variables,
    IReadOnlyList<WorkflowVariableSource>? VariableSources,
    string? BusinessCode,
    string? BusinessTitle,
    string? SessionId);

/// <summary>预检问题：<see cref="Code"/> 为工具层错误码，<see cref="Message"/> 为用户可见中文说明。</summary>
public sealed record WorkflowProposalIssue(string Code, string Message);

/// <summary>
/// 工作流提案错误码：创建侧（AI 适配器）与校验侧（Workflow 模块）共用同一组字面量，
/// 避免两处各写一次导致前端提示口径漂移。
/// </summary>
public static class WorkflowProposalCodes
{
    /// <summary>缺少必填字段</summary>
    public const string MissingRequiredField = "missing_required_field";

    /// <summary>存在无法代填控件，需前往页面办理</summary>
    public const string ProcessRequiresManualForm = "process_requires_manual_form";

    /// <summary>取值格式或枚举越界</summary>
    public const string InvalidArguments = "invalid_arguments";

    /// <summary>流程不存在、未发布或当前用户无权发起</summary>
    public const string ProcessNotStartable = "process_not_startable";

    /// <summary>待办不存在、已办理或当前用户无权查看</summary>
    public const string TaskNotFound = "task_not_found";

    /// <summary>businessId 命中多条待办，需模型请用户明确</summary>
    public const string MultipleTasksFound = "multiple_tasks_found";
}

/// <summary>
/// 发起提案预检结果：<see cref="CanProceed"/> 为 false 时 <see cref="Issues"/> 非空且不生成提案；
/// 为 true 时 <see cref="Payload"/> 可直接持久化为 <c>sys_ai_tool_action.payload_json</c>。
/// </summary>
public sealed record WorkflowStartProposalResult(
    bool CanProceed,
    IReadOnlyList<WorkflowProposalIssue> Issues,
    string FlowCode,
    long? DefinitionId,
    string FlowName,
    string BusinessId,
    string ExpectedRevision,
    string? BusinessCode,
    string BusinessTitle,
    string SponsorName,
    WorkflowStartActionPayload? Payload);

/// <summary>
/// 审批提案载荷：确认执行只消费这四个字段；跳转类型由服务端从 action 映射为 PASS/REJECT，
/// 不接受模型直接传入 SkipType / TargetNode 白名单之外的值。
/// </summary>
public sealed record WorkflowCompleteActionPayload(
    [property: JsonPropertyName("taskId")] long TaskId,
    [property: JsonPropertyName("skipType")] string SkipType,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("targetNodeCode")] string? TargetNodeCode);

/// <summary>审批载荷序列化口径（与发起载荷共用 Web 默认选项）。</summary>
public static class WorkflowCompletePayload
{
    /// <summary>统一 JSON 选项（Web 默认：camelCase + 忽略大小写）</summary>
    public static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    /// <summary>序列化为持久化载荷</summary>
    public static string Serialize(WorkflowCompleteActionPayload payload)
        => JsonSerializer.Serialize(payload, SerializerOptions);

    /// <summary>反序列化载荷；内容损坏返回 null（由调用方给出可读错误）</summary>
    public static WorkflowCompleteActionPayload? Deserialize(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WorkflowCompleteActionPayload>(payloadJson, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>审批提案预检请求（只含模型给出的业务内容与会话归属）。</summary>
public sealed record WorkflowCompleteProposalRequest(
    long? TaskId,
    string? BusinessId,
    string? Action,
    string? Comment,
    string? TargetNodeCode,
    string? SessionId);

/// <summary>
/// 审批提案预检结果：<see cref="CanProceed"/> 为 false 时 <see cref="Issues"/> 非空且不生成提案；
/// 为 true 时 <see cref="Payload"/> 可直接持久化。
/// </summary>
public sealed record WorkflowCompleteProposalResult(
    bool CanProceed,
    IReadOnlyList<WorkflowProposalIssue> Issues,
    long TaskId,
    string FlowName,
    string BusinessTitle,
    string Action,
    string ActionLabel,
    string? Comment,
    string? TargetNodeCode,
    string? TargetNodeName,
    WorkflowCompleteActionPayload? Payload);
