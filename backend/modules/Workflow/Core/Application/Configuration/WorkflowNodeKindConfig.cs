using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Configuration;

/// <summary>节点业务种类常量（与领域层 <see cref="WorkflowNodeKind"/> 保持同一份取值）</summary>
public static class WorkflowNodeKindConstants
{
    /// <summary>节点种类在 node.ext 中的编码</summary>
    public const string ExtCode = WorkflowNodeKind.ExtCode;

    /// <summary>审批人（缺省）</summary>
    public const string Approval = WorkflowNodeKind.Approval;

    /// <summary>抄送人（穿透节点，不产生待办）</summary>
    public const string Cc = WorkflowNodeKind.Cc;

    /// <summary>办理人（只填单，产生待办但不可审批/退回）</summary>
    public const string Recipient = WorkflowNodeKind.Recipient;

    /// <summary>自动化/连接器（穿透节点，执行动作后继续）</summary>
    public const string Automation = WorkflowNodeKind.Automation;

    /// <summary>子流程（启动子实例并阻塞，子实例完成后恢复父流程）</summary>
    public const string SubProcess = WorkflowNodeKind.SubProcess;

    /// <summary>规则集（穿透节点，按规则命中写变量并选择分支）</summary>
    public const string Decision = WorkflowNodeKind.Decision;
}

/// <summary>
/// 节点种类解析：读取 node.ext 的 NodeKindEnum；空值或未知值统一归一为审批人。
/// 未知值不报错，保证旧定义/新前端前向兼容。
/// </summary>
public sealed record WorkflowNodeKindConfig(string Kind)
{
    /// <summary>是否为审批人节点</summary>
    public bool IsApproval => Kind == WorkflowNodeKindConstants.Approval;

    /// <summary>是否为抄送人节点</summary>
    public bool IsCc => Kind == WorkflowNodeKindConstants.Cc;

    /// <summary>是否为办理人节点</summary>
    public bool IsRecipient => Kind == WorkflowNodeKindConstants.Recipient;

    /// <summary>是否为自动化节点</summary>
    public bool IsAutomation => Kind == WorkflowNodeKindConstants.Automation;

    /// <summary>是否为子流程节点</summary>
    public bool IsSubProcess => Kind == WorkflowNodeKindConstants.SubProcess;

    /// <summary>是否为规则集节点</summary>
    public bool IsDecision => Kind == WorkflowNodeKindConstants.Decision;

    /// <summary>解析节点种类</summary>
    public static WorkflowNodeKindConfig Parse(FlowNode node)
        => Parse(node.Ext);

    /// <summary>解析扩展属性中的节点种类</summary>
    public static WorkflowNodeKindConfig Parse(string? ext)
        => new(WorkflowNodeKind.Resolve(ext));
}
