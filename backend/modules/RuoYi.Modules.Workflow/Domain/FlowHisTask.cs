namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 历史任务记录（flow_his_task，warm-flow 核心表）：每次办理留痕一条，审批记录/流程图轨迹的数据源。
/// 表只有 create_time/update_time（无 create_by/update_by/create_dept），故不继承 <see cref="WarmFlowEntity"/>。
/// </summary>
public class FlowHisTask : EntityBase
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>待办任务id</summary>
    public long TaskId { get; set; }

    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型</summary>
    public int? NodeType { get; set; }

    /// <summary>目标节点编码</summary>
    public string? TargetNodeCode { get; set; }

    /// <summary>目标节点名称</summary>
    public string? TargetNodeName { get; set; }

    /// <summary>审批人（用户 id 字符串，多人逗号分隔）</summary>
    public string? Approver { get; set; }

    /// <summary>协作方式（none无 transfer转办 delegate委派 add_signer加签 remove_signer减签）</summary>
    public string CooperateType { get; set; } = "none";

    /// <summary>协作人</summary>
    public string? Collaborator { get; set; }

    /// <summary>流转类型（PASS通过 REJECT退回 NONE无动作）</summary>
    public string SkipType { get; set; } = WorkflowSkipType.NONE;

    /// <summary>任务状态（见 <see cref="WorkflowTaskStatus"/>）</summary>
    public string FlowStatus { get; set; } = WorkflowTaskStatus.PENDING;

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>审批意见</summary>
    public string? Message { get; set; }

    /// <summary>任务变量</summary>
    public string? Variable { get; set; }

    /// <summary>业务详情（业务表对象 json 字符串）</summary>
    public string? Ext { get; set; }

    /// <summary>创建时间（任务开始时间）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间（审批完成时间）</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标志</summary>
    public string? DelFlag { get; set; } = "0";
}
