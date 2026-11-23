namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 待办任务（flow_task，warm-flow 核心表）：运行中的审批任务，办理完成即迁出（历史记录落 flow_his_task）。
/// 表无 create_dept 列，故继承 <see cref="WarmFlowEntity"/>。
/// </summary>
public class FlowTask : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>任务状态（见 <see cref="WorkflowTaskStatus"/>）</summary>
    public string FlowStatus { get; set; } = WorkflowTaskStatus.Pending;

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }
}

/// <summary>
/// 流程用户（flow_user，warm-flow 核心表）：任务办理人/转办人/委托人/抄送人。
/// associated 关联 flow_task.id（抄送人关联 flow_his_task.id）；type 见 <see cref="WorkflowUserType"/>。
/// </summary>
public class FlowUser : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>人员类型（1审批人 2转办人 3委托人 4抄送人）</summary>
    public string Type { get; set; } = WorkflowUserType.Approver;

    /// <summary>权限人（用户 id 字符串）</summary>
    public string? ProcessedBy { get; set; }

    /// <summary>关联id（待办任务 id；抄送人记录为 flow_his_task.id）</summary>
    public long Associated { get; set; }
}

/// <summary>
/// 流程实例业务扩展（flow_instance_biz_ext）：业务编码/业务标题等展示字段，列表页 join 输出。
/// 该表带 create_dept，故继承 <see cref="LogicalDeleteEntity"/>。
/// </summary>
public class FlowInstanceBizExt : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>流程实例id</summary>
    public long? InstanceId { get; set; }

    /// <summary>业务id</summary>
    public string? BusinessId { get; set; }
}
