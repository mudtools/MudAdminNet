using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例版本迁移的不可变执行计划：校验器一次完成「加载 + 判定 + 节点映射」，
/// 应用器只按 <see cref="MappedNodes"/> / <see cref="TaskTargets"/> / <see cref="TokenTargets"/> 落库，不再重复判断。
/// </summary>
public sealed record WorkflowMigrationPlan(
    FlowInstance Instance,
    FlowDefinition Current,
    FlowDefinition Target,
    IReadOnlyList<FlowTask> Tasks,
    IReadOnlyList<FlowToken> RunningTokens,
    IReadOnlyList<FlowEventWait> AttachedWaits,
    IReadOnlyDictionary<string, FlowNode> MappedNodes,
    IReadOnlyList<FlowNode> TargetNodes,
    WorkflowFormBinding DefaultBinding,
    FlowFormData? FormProjection,
    IReadOnlyDictionary<long, FlowNode> TaskTargets,
    IReadOnlyDictionary<long, FlowNode> TokenTargets);
