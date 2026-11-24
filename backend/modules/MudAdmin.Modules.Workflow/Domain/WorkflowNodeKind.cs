namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 节点业务种类（存放在 node.ext 的 NodeKindEnum；缺省为审批人，旧定义零迁移）。
/// 纯静态解析，不依赖应用层，供领域规则（发布校验）与引擎共用。
/// </summary>
public static class WorkflowNodeKind
{
    /// <summary>节点种类在 node.ext 中的编码</summary>
    public const string ExtCode = "NodeKindEnum";

    /// <summary>审批人（缺省）</summary>
    public const string Approval = "approval";

    /// <summary>抄送人（穿透节点，不产生待办）</summary>
    public const string Cc = "cc";

    /// <summary>办理人（只填单，产生待办但不可审批/退回）</summary>
    public const string Recipient = "recipient";

    /// <summary>自动化/连接器（穿透节点，执行动作后继续）</summary>
    public const string Automation = "automation";

    /// <summary>子流程（启动子实例并阻塞，子实例完成后恢复父流程）</summary>
    public const string SubProcess = "subProcess";

    /// <summary>规则集（穿透节点，按规则命中写变量并选择分支）</summary>
    public const string Decision = "decision";

    /// <summary>解析节点种类；空值、非法 JSON 或未知值统一归一为审批人</summary>
    public static string Resolve(string? ext) => Normalize(WorkflowNodeExt.ReadValue(ext, ExtCode));

    /// <summary>是否自动化节点</summary>
    public static bool IsAutomation(string? ext) => Resolve(ext) == Automation;

    /// <summary>是否子流程节点</summary>
    public static bool IsSubProcess(string? ext) => Resolve(ext) == SubProcess;

    /// <summary>是否规则集节点</summary>
    public static bool IsDecision(string? ext) => Resolve(ext) == Decision;

    private static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            Cc => Cc,
            Recipient => Recipient,
            Automation => Automation,
            "subprocess" => SubProcess,
            Decision => Decision,
            _ => Approval
        };
}
