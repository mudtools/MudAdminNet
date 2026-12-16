using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 办理后段输入：门面在短路判定通过后封装，供 <see cref="WorkflowCompletionOutcomeWriter"/> 继续完成链并落库。
/// </summary>
internal sealed record WorkflowCompletionOutcome(
    WorkflowCompletionContext Completion,
    FlowTask Task,
    FlowInstance Instance,
    FlowDefinition Definition,
    IReadOnlyList<FlowNode> Nodes,
    IReadOnlyList<FlowSkip> Skips,
    FlowNode CurrentNode,
    FlowCompleteBo Request,
    bool Reject,
    string SkipType,
    Dictionary<string, object?> VariableMap,
    string VariableJson,
    string ApplyNodeCode,
    long UserId);

/// <summary>办理后段结果：<see cref="Finished"/> 表示实例已终态，供门面记录完成遥测。</summary>
internal sealed record WorkflowCompletionOutcomeResult(bool Finished);
