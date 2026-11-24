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

    /// <summary>所属令牌id（flow_token.id，任务与令牌一对一）</summary>
    public long? TokenId { get; set; }

    /// <summary>节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>任务状态（见 <see cref="WorkflowTaskStatus"/>）</summary>
    public string FlowStatus { get; set; } = WorkflowTaskStatus.Pending;

    /// <summary>表单绑定快照 JSON（任务生成时的生效绑定，见 <see cref="WorkflowFormBinding"/>）</summary>
    public string? FormBinding { get; set; }

    /// <summary>
    /// 顺签待办队列（逗号分隔的用户 id）：仅顺签节点且办理人不止一位时写入。
    /// 队列中的用户在 flow_task_user 里没有待办权限，须等前一位通过后依次转为正式待办。
    /// </summary>
    public string? PendingHandlers { get; set; }

    /// <summary>
    /// 候选池任务的认领人：节点无人可审且兜底为 candidate 时无办理人，由用户认领后写入；
    /// 条件更新保证并发认领只有一方成功。非候选任务恒为空。
    /// </summary>
    public long? ClaimedBy { get; set; }
}

/// <summary>
/// 任务归属用户（flow_task_user，warm-flow 核心表）：待办任务行的办理人/转办人/委托人。
/// task_id 关联 flow_task.id 或 flow_his_task.id（历史任务还原/拿回按后者回填）；
/// type 见 <see cref="WorkflowUserType"/>；抄送人统一落 flow_cc。
/// </summary>
public class FlowTaskUser : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>人员类型（APPROVER 审批人 / TRANSFER 转办人 / DELEGATE 委托人）</summary>
    public string Type { get; set; } = WorkflowUserType.Approver;

    /// <summary>权限人（用户 id）</summary>
    public long UserId { get; set; }

    /// <summary>关联任务 id（待办为 flow_task.id，历史还原为 flow_his_task.id）</summary>
    public long TaskId { get; set; }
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
