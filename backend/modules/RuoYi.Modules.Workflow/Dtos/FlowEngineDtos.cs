namespace RuoYi.Modules.Workflow.Dtos;

/// <summary>发起流程入参（对应源 startWorkFlow：flowCode/definitionId + 业务 id + 流程变量）</summary>
public class FlowStartBo
{
    /// <summary>流程编码（与 DefinitionId 二选一，优先 DefinitionId）</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程定义 id（指定版本时使用）</summary>
    public long? DefinitionId { get; set; }

    /// <summary>业务 id（业务表主键字符串）</summary>
    public string? BusinessId { get; set; }

    /// <summary>业务编码（写入 flow_instance_biz_ext）</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题（写入 flow_instance_biz_ext）</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>流程变量</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}

/// <summary>办理任务入参（对应源 completeTask：pass/reject + 任意跳转节点 + 意见 + 变量）</summary>
public class FlowCompleteBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>跳转类型（PASS 通过 / REJECT 退回；缺省 PASS）</summary>
    public string? SkipType { get; set; }

    /// <summary>目标节点编码（任意跳转/退回指定节点时必填）</summary>
    public string? TargetNodeCode { get; set; }

    /// <summary>审批意见</summary>
    public string? Message { get; set; }

    /// <summary>流程变量（合并写入实例与历史任务）</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}

/// <summary>终止任务入参（对应源 terminationTask）</summary>
public class FlowTerminateBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>终止原因（写入历史任务意见）</summary>
    public string? Comment { get; set; }
}

/// <summary>撤销流程入参（对应源 cancelProcessApply）</summary>
public class FlowCancelBo
{
    /// <summary>业务 id</summary>
    public string? BusinessId { get; set; }

    /// <summary>撤销原因</summary>
    public string? Message { get; set; }
}

/// <summary>作废流程入参（对应源 invalid）</summary>
public class FlowInvalidBo
{
    /// <summary>流程实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>作废意见</summary>
    public string? Comment { get; set; }
}

/// <summary>
/// 任务协作操作入参（对应源 FlowTaskOperationBo）：type = transfer 转办 / depute 委派 /
/// addSignature 加签 / reduceSignature 减签；handlers 为目标用户 id。
/// </summary>
public class FlowTaskOperationBo
{
    /// <summary>操作类型</summary>
    public string? Type { get; set; }

    /// <summary>目标用户 id（多个）</summary>
    public List<string>? Handlers { get; set; }

    /// <summary>备注/意见（写入协作留痕）</summary>
    public string? Message { get; set; }
}

/// <summary>驳回到申请人人参（对应源 FlowBackProcessBo；目标节点固定为申请人节点）</summary>
public class FlowBackProcessBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>目标节点编码（保留字段，服务端固定取申请人节点）</summary>
    public string? NodeCode { get; set; }

    /// <summary>退回意见</summary>
    public string? Message { get; set; }
}

/// <summary>催办入参（对应源 FlowUrgeTaskBo）</summary>
public class FlowUrgeTaskBo
{
    /// <summary>任务 id 列表</summary>
    public List<long>? TaskIdList { get; set; }

    /// <summary>催办消息类型（保留字段，当前统一走站内消息推送）</summary>
    public List<string>? MessageType { get; set; }

    /// <summary>催办内容（缺省"单据审批提醒"）</summary>
    public string? Message { get; set; }
}

/// <summary>流程变量更新入参（对应源 updateVariable）</summary>
public class FlowVariableBo
{
    /// <summary>流程实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>待合并变量</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}
