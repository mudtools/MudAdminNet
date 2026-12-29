using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

/// <summary>
/// 单次分支执行上下文：把调度层原先在方法间逐参搬运的运行级事实（编译图、请求、运行上下文、画布、节点、游标、
/// 流式许可、观察者、取消、续跑入参）收敛为一个对象，消除 10~12 参数的长签名；
/// 续跑载荷的注入口径（顶层节点 / 宏节点 / 宏内子节点三处判定）也在此收口，避免各调用点各写一遍。
/// </summary>
public sealed record BranchExecution(
    AiCompiledWorkflow Workflow,
    AiWorkflowRunRequest Request,
    AiWorkflowRunContext Run,
    AiCanvasState Canvas,
    AiCompiledNode Node,
    int Cursor,
    bool AllowStreaming,
    IAiRunObserver? Observer,
    AiWorkflowRunResume? Resume,
    string? ResumeTargetNodeId,
    CancellationToken Ct)
{
    /// <summary>宏内子节点重试抑制：为 true 时子节点失败不放大为整宏快速失败。</summary>
    public bool? SuppressFailFast { get; init; }

    /// <summary>顶层节点续跑载荷：仅当检查点节点即本节点时注入。</summary>
    public JsonElement? ResumePayloadFor(AiCompiledNode node)
        => Resume is not null && string.Equals(Resume.NodeId, node.NodeId, StringComparison.Ordinal)
            ? Resume.Payload
            : null;

    /// <summary>宏节点续跑载荷：检查点载体是宏节点，且已解析出宏内真实被挂起的子节点时才注入。</summary>
    public JsonElement? ResumePayloadForMacro(AiCompiledNode macro)
        => Resume is not null
           && string.Equals(Resume.NodeId, macro.NodeId, StringComparison.Ordinal)
           && !string.IsNullOrEmpty(ResumeTargetNodeId)
            ? Resume.Payload
            : null;

    /// <summary>宏内子节点的续跑入参：仅挂起目标子节点获得一次重跑机会，载荷缺省补 JSON null。</summary>
    public AiWorkflowRunResume? ChildResume(AiCompiledNode child, JsonElement? payload)
        => ResumeTargetNodeId is not null && string.Equals(ResumeTargetNodeId, child.NodeId, StringComparison.Ordinal)
            ? new AiWorkflowRunResume(child.NodeId, payload ?? AiWorkflowRunSupport.JsonNull(), Canvas)
            : null;
}

/// <summary>
/// 单分支执行的归一化结果：成功数据 / 失败码 / 挂起明细 / 是否快速失败；
/// <see cref="FailureNotified"/> 表示失败事件已回调，调度器不得重复通知。
/// </summary>
internal readonly record struct InFlightOutcome(
    AiCompiledNode Node,
    AiCanvasState Canvas,
    int Cursor,
    AiNodeExecutionData? Data,
    string? FailureCode,
    string? FailureMessage,
    bool FailFast,
    AiNodeSuspend? Suspend,
    bool FailureNotified = false);

/// <summary>分支执行入口：调度器与宏子图共用同一份「跑一条分支」的实现，杜绝两份调度语义。</summary>
internal interface IAiBranchRunner
{
    /// <summary>执行单个节点的完整分支（含宏分派、重试与失败收敛）。</summary>
    Task<InFlightOutcome> RunAsync(BranchExecution execution);
}
