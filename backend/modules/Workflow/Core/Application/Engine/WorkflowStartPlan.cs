using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 发起计划值对象：把「加载校验」与「落库」两次调用之间的全部输入显式化，避免协作者持有请求态字段。
/// <para>
/// 人工发起：<see cref="Variables"/> 已是变量归一化后的最终结果（在线表单取准备管线变量，业务表单取发起入参）。
/// 自动发起：<see cref="Variables"/> 同为最终结果，由 <see cref="WorkflowAutoStartService"/> 完成内置变量归一后写入；
/// 写入器不再重建内置变量——旧实现二次构建只是用同值覆盖，语义等价。
/// </para>
/// </summary>
internal sealed record WorkflowStartPlan(
    FlowDefinition Definition,
    IReadOnlyList<FlowNode> Nodes,
    IReadOnlyList<FlowSkip> Skips,
    FlowNode StartNode,
    FlowNode ApplyNode,
    WorkflowFormBinding Binding,
    WorkflowFormStartPreparation? Preparation,
    long InitiatorId,
    long? InitiatorDeptId,
    Dictionary<string, object?> Variables,
    string BusinessId,
    string? BusinessCode,
    string? BusinessTitle,
    string SourceLabel);
