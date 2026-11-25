namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程实例（flow_instance，warm-flow 核心表）。
/// flow_status 取 <see cref="WorkflowStatus"/>；definition_id 固定执行版本（一版本一行），
/// 流程图与追溯直接读定义三表，不再冗余 def_json 快照。
/// </summary>
public class FlowInstance : ConcurrencyEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>发起时的定义版本快照（definition_id 已固定版本，冗余留痕便于排查）</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>业务id（业务表主键字符串）</summary>
    public string BusinessId { get; set; } = string.Empty;

    /// <summary>业务编码（列表展示与业务检索）</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题（列表展示）</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>活跃业务号唯一键：运行态等于业务id，终态置空以允许同一业务重新发起。</summary>
    public string? ActiveBusinessKey { get; set; }

    /// <summary>当前节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>当前节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>当前节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>流程变量（json 字符串，引擎合并写入）</summary>
    public string? Variable { get; set; }

    /// <summary>父实例id（子流程实例回指父实例；普通发起为空）</summary>
    public long? ParentInstanceId { get; set; }

    /// <summary>父令牌id（子流程节点上的 WAITING_SUB 令牌，子实例结束时据此恢复父流程）</summary>
    public long? ParentTokenId { get; set; }

    /// <summary>流程状态（draft/waiting/back/cancel/finish/invalid/termination）</summary>
    public string FlowStatus { get; set; } = WorkflowStatus.Draft;

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; } = WorkflowActivityStatus.Active;

    /// <summary>
    /// 实例默认表单绑定快照 JSON（发起时由开始节点绑定固化）：节点未单独配置绑定时，
    /// 新任务沿用该快照；历史单据也以任务/历史行上的绑定快照渲染。
    /// </summary>
    public string? FormBinding { get; set; }

    /// <summary>扩展字段，预留给业务系统使用</summary>
    public string? Ext { get; set; }

    public void TransitionTo(string status)
    {
        WorkflowInstanceState.EnsureTransition(FlowStatus, status);
        FlowStatus = status;
        SyncActiveBusinessKey();
    }

    public void SetActivityStatus(int status)
    {
        if (WorkflowInstanceState.IsTerminal(FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        ActivityStatus = status;
    }

    public void SyncActiveBusinessKey()
        => ActiveBusinessKey = WorkflowInstanceState.IsTerminal(FlowStatus) ? null : BusinessId;
}
