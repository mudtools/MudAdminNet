namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程实例（flow_instance，warm-flow 核心表）。
/// flow_status 取 <see cref="WorkflowStatus"/>；def_json 为启动时的定义快照，仅用于流程图渲染与追溯，
/// 流转读当前定义（设计器对已产生实例的版本禁止原地修改，见 SaveWarmFlowDefinitionCommand）。
/// </summary>
public class FlowInstance : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>业务id（业务表主键字符串）</summary>
    public string BusinessId { get; set; } = string.Empty;

    /// <summary>当前节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>当前节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>当前节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>流程变量（json 字符串，引擎合并写入）</summary>
    public string? Variable { get; set; }

    /// <summary>流程状态（draft/waiting/back/cancel/finish/invalid/termination）</summary>
    public string FlowStatus { get; set; } = WorkflowStatus.Draft;

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; } = WorkflowActivityStatus.Active;

    /// <summary>流程定义快照 json</summary>
    public string? DefJson { get; set; }

    /// <summary>扩展字段，预留给业务系统使用</summary>
    public string? Ext { get; set; }
}
