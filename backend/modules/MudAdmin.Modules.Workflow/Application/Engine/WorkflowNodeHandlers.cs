using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>节点处理器上下文：穿透节点就地执行时可见的定义/实例/节点/流程变量。</summary>
public sealed record WorkflowNodeContext(
    FlowDefinition Definition,
    FlowInstance Instance,
    FlowNode Node,
    Dictionary<string, object?> Variables);

/// <summary>
/// 节点处理器：按节点种类就地执行并继续向后解析；返回 false 表示该节点需要阻塞
/// （审批/办理人/事件/结束由推进核心落待办或等待行）。
/// </summary>
public interface IWorkflowNodeHandler
{
    /// <summary>节点种类编码（见 <see cref="WorkflowNodeKind"/>）</summary>
    string Kind { get; }

    /// <summary>就地执行；返回 true 表示已消费该节点并继续向后解析</summary>
    Task<bool> TryExecuteAsync(WorkflowNodeContext context, CancellationToken ct);
}

/// <summary>
/// 节点处理器注册表：按 NodeKind 解析，新增可穿透节点种类只需新增处理器并注册，
/// 不改引擎推进核心。
/// </summary>
public sealed class WorkflowNodeHandlerRegistry(IEnumerable<IWorkflowNodeHandler> handlers)
{
    private readonly Dictionary<string, IWorkflowNodeHandler> _handlers = handlers
        .GroupBy(handler => handler.Kind, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    /// <summary>按节点种类取处理器；未注册的种类返回 null（按阻塞节点处理）</summary>
    public IWorkflowNodeHandler? Resolve(string kind) => _handlers.GetValueOrDefault(kind);
}
