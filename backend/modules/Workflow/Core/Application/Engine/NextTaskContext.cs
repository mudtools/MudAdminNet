using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 下一节点待办的创建上下文：流程实例、定义、变量，以及并行/包容分裂的谱系信息
/// （分支键、分裂源节点编码、父令牌）。待办推进、办理结果回写、管理员干预三条路径共用，
/// 避免 <see cref="WorkflowNextTaskPlanner.CreateAsync"/> 的长参数在多层调用间透传。
/// </summary>
internal sealed record NextTaskContext(
    FlowInstance Instance,
    FlowDefinition Definition,
    IReadOnlyDictionary<string, object?>? Variables,
    string? BranchKey = null,
    string? SplitNodeCode = null,
    long? ParentTokenId = null);
