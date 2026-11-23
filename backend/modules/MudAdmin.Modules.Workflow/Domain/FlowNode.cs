namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程节点（flow_node，warm-flow 核心表）。
/// 节点与跳转分离存放：<see cref="FlowSkip.NowNodeCode"/> 指向本节点编码；
/// 节点类型决定校验规则（开始/中间/结束/网关），见 <see cref="FlowDefinitionRules"/>。
/// 表无 create_dept 列，故继承 <see cref="WarmFlowEntity"/>。
/// </summary>
public class FlowNode : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>节点类型（0开始 1中间 2结束 3互斥网关 4并行网关 5包容网关）</summary>
    public int NodeType { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程节点编码（同一流程内唯一）</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>流程节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>展示名：节点名称缺省回退节点编码</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(NodeName) ? NodeCode : NodeName!;

    /// <summary>权限标识（权限类型:权限标识，多个用 @@ 隔开；办理人表达式）</summary>
    public string? PermissionFlag { get; set; }

    /// <summary>流程签署比例值（&gt;0 为票签/会签）</summary>
    public string? NodeRatio { get; set; }

    /// <summary>坐标</summary>
    public string? Coordinate { get; set; }

    /// <summary>任意结点跳转</summary>
    public string? AnyNodeSkip { get; set; }

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>节点扩展属性（json）</summary>
    public string? Ext { get; set; }

    /// <summary>事件类型（TIMER_CATCH/MESSAGE_CATCH 等；空表示普通审批节点）</summary>
    public string? EventType { get; set; }

    /// <summary>事件名称（消息事件使用）</summary>
    public string? EventName { get; set; }

    /// <summary>边界事件挂载的节点编码</summary>
    public string? AttachedToNodeCode { get; set; }

    /// <summary>是否中断（边界事件）</summary>
    public string? Interrupting { get; set; }
}

/// <summary>节点跳转关联（flow_skip，warm-flow 核心表）</summary>
public class FlowSkip : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>当前节点编码</summary>
    public string NowNodeCode { get; set; } = string.Empty;

    /// <summary>当前节点类型</summary>
    public int? NowNodeType { get; set; }

    /// <summary>下一节点编码</summary>
    public string NextNodeCode { get; set; } = string.Empty;

    /// <summary>下一节点类型</summary>
    public int? NextNodeType { get; set; }

    /// <summary>跳转名称</summary>
    public string? SkipName { get; set; }

    /// <summary>跳转类型（PASS通过 REJECT退回）</summary>
    public string? SkipType { get; set; }

    /// <summary>跳转条件（表达式）</summary>
    public string? SkipCondition { get; set; }

    /// <summary>坐标</summary>
    public string? Coordinate { get; set; }
}
