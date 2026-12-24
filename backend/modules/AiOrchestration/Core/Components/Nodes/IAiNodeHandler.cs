using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Human;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes;

/// <summary>
/// 节点处理器（FR-B.2）：按组件类型消费 <see cref="AiNodeExecutionContext"/>，
/// 返回归一化执行数据。处理器不得接触调度器内部结构，也不得直接落库。
/// </summary>
public interface IAiNodeHandler
{
    /// <summary>处理的节点类型（与 <c>AiNodeTypes</c> 常量一致）。</summary>
    string NodeType { get; }

    /// <summary>执行节点；异常由调度器统一收敛为失败明细。</summary>
    Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default);
}

/// <summary>内置节点处理器集合：默认注册全部基础组件与人工挂起骨架。</summary>
public static class AiNodeHandlerSet
{
    /// <summary>创建包含全部内置处理器的序列（DI 可整体注入）。</summary>
    public static IEnumerable<IAiNodeHandler> CreateDefault()
        => [
            new BeginNodeHandler(),
            new LlmNodeHandler(),
            new AgentNodeHandler(),
            new RetrievalNodeHandler(),
            new ToolNodeHandler(),
            new CodeNodeHandler(),
            new ConditionNodeHandler(),
            new SwitchNodeHandler(),
            new CategorizeNodeHandler(),
            new ScoredNodeHandler(),
            new VariableNodeHandler(),
            new MessageNodeHandler(),
            new UserFillUpNodeHandler(),
            new ApprovalNodeHandler(),
        ];
}
