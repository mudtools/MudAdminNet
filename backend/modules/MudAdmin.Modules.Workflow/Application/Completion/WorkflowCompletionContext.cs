using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链路上下文（对应源 LiteFlow 办理链的 <c>Context</c>）：
/// 由责任链逐步填充——加载 → 变量归一 → 目标节点解析，引擎只消费最终结果。
/// </summary>
public sealed class WorkflowCompletionContext(FlowCompleteBo request)
{
    /// <summary>原始办理入参</summary>
    public FlowCompleteBo Request { get; } = request;

    /// <summary>当前待办</summary>
    public FlowTask Task { get; set; } = null!;

    /// <summary>流程实例</summary>
    public FlowInstance Instance { get; set; } = null!;

    /// <summary>流程定义</summary>
    public FlowDefinition Definition { get; set; } = null!;

    /// <summary>定义下的节点</summary>
    public IReadOnlyList<FlowNode> Nodes { get; set; } = [];

    /// <summary>定义下的跳转</summary>
    public IReadOnlyList<FlowSkip> Skips { get; set; } = [];

    /// <summary>当前办理人</summary>
    public long UserId { get; set; }

    /// <summary>是否退回</summary>
    public bool Reject { get; set; }

    /// <summary>归一后的跳转类型（PASS/REJECT）</summary>
    public string SkipType { get; set; } = WorkflowSkipType.Pass;

    /// <summary>当前节点</summary>
    public FlowNode CurrentNode { get; set; } = null!;

    /// <summary>申请人节点编码</summary>
    public string ApplyNodeCode { get; set; } = string.Empty;

    /// <summary>合并后的流程变量（可变字典，供监听器改写）</summary>
    public Dictionary<string, object?> VariableMap { get; set; } = [];

    /// <summary>变量序列化结果（监听器执行后快照）</summary>
    public string VariableJson { get; set; } = string.Empty;

    /// <summary>直接下一节点（网关展开前）</summary>
    public FlowNode? NextNode { get; set; }

    /// <summary>网关展开后的目标节点集合（并行/包容分支多条）</summary>
    public IReadOnlyList<FlowNode> NextNodes { get; set; } = [];

    /// <summary>主目标节点（首条分支）</summary>
    public FlowNode TargetNode { get; set; } = null!;

    /// <summary>候选节点是并行/包容汇聚网关时停止展开，交由引擎做到达计数</summary>
    public FlowNode? JoinNode { get; set; }

    /// <summary>退回时的上一办理历史（用于定位退回节点办理人）</summary>
    public FlowHisTask? LastHis { get; set; }
}
