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

    /// <summary>业务扩展（前端 StartWorkFlowReqData.flowInstanceBizExtBo：businessCode/businessTitle）</summary>
    public FlowInstanceBizExtBo? FlowInstanceBizExtBo { get; set; }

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

    /// <summary>附件 id（源 CompleteTaskBo.fileId，落历史任务 ext）</summary>
    public string? FileId { get; set; }

    /// <summary>抄送人（源 flowCopyList；办理/退回后写入抄送历史与 flow_user type=4）</summary>
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }

    /// <summary>下一步办理人（key=节点编码，value=用户 id 逗号串；转成 pass:/back: 变量）</summary>
    public Dictionary<string, string>? AssigneeMap { get; set; }

    /// <summary>通知方式（源 messageType，随流程变量透出给监听器）</summary>
    public List<string>? MessageType { get; set; }

    /// <summary>通知内容（源 notice，随流程变量透出给监听器）</summary>
    public string? Notice { get; set; }
}

/// <summary>
/// 在线表单办理入参（源 FlowDto 的表单数据 + 办理扩展）：
/// 查询参数承载 taskId/skipType/message/nodeCode，请求体承载 formData 与办理扩展。
/// </summary>
public class FlowExecuteHandleBo
{
    /// <summary>表单数据（写入流程变量 formData）</summary>
    public Dictionary<string, object?>? FormData { get; set; }

    /// <summary>附件 id</summary>
    public string? FileId { get; set; }

    /// <summary>抄送人</summary>
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }

    /// <summary>下一步办理人（key=节点编码，value=用户 id 逗号串）</summary>
    public Dictionary<string, string>? AssigneeMap { get; set; }

    /// <summary>通知方式</summary>
    public List<string>? MessageType { get; set; }

    /// <summary>通知内容</summary>
    public string? Notice { get; set; }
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

/// <summary>作废流程入参（源 FlowInvalidBo：id + comment）</summary>
public class FlowInvalidBo
{
    /// <summary>流程实例 id（源字段名 id，前端按 id 提交）</summary>
    public long? Id { get; set; }

    /// <summary>作废意见</summary>
    public string? Comment { get; set; }
}

/// <summary>
/// 任务协作操作入参（对应源 TaskOperationBo：taskId + 委派/转办 userId 或加签/减签 userIds）。
/// 操作类型在路由 <c>taskOperation/{taskOperation}</c> 上（delegateTask/transferTask/addSignature/reductionSignature）。
/// </summary>
public class FlowTaskOperationBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>委派/转办目标用户 id（单值）</summary>
    public string? UserId { get; set; }

    /// <summary>加签/减签目标用户 id（多值）</summary>
    public List<string>? UserIds { get; set; }

    /// <summary>备注/意见（写入协作留痕）</summary>
    public string? Message { get; set; }
}

/// <summary>驳回到申请人人参（对应源 FlowBackProcessBo；目标节点固定为申请人节点）</summary>
public class FlowBackProcessBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>目标节点编码：为空时退到申请人节点；指定时按落点白名单校验</summary>
    public string? NodeCode { get; set; }

    /// <summary>退回意见</summary>
    public string? Message { get; set; }

    /// <summary>附件 id（源 backProcess.fileId，落历史任务 ext）</summary>
    public string? FileId { get; set; }
}

/// <summary>
/// 跨栈流程事件回调入参（POST /workflow/callback/processEvent，Java 侧车 → .NET）：
/// 字段与源 ProcessEvent 对齐；eventKey 由调用方提供时按其去重，缺省时按实例+状态+节点推导。
/// </summary>
public class ProcessCallbackBo
{
    /// <summary>流程实例 id（Java 侧实例，本端只做业务回写，不校验收敛）</summary>
    public long? InstanceId { get; set; }

    /// <summary>业务 id（回写目标）</summary>
    public string? BusinessId { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>流程状态（waiting/back/finish/cancel/termination/invalid…）</summary>
    public string? FlowStatus { get; set; }

    /// <summary>附加说明</summary>
    public string? Message { get; set; }

    /// <summary>幂等事件键（同一事件重复投递只处理一次）</summary>
    public string? EventKey { get; set; }
}

/// <summary>
/// 拿回入参（本端新增端点 POST /workflow/task/takeBack）：
/// hisTaskId 取"已办"列表的历史任务 id（待办已关闭，只能凭历史记录定位）。
/// </summary>
public class FlowTakeBackBo
{
    /// <summary>历史任务 id（已办理记录）</summary>
    public long? HisTaskId { get; set; }

    /// <summary>拿回说明</summary>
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

/// <summary>修改流程变量入参（源 FlowVariableBo：instanceId + key + value，单键覆盖）</summary>
public class FlowVariableBo
{
    /// <summary>流程实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>变量键</summary>
    public string? Key { get; set; }

    /// <summary>变量值（前端按所选类型提交，保留 JSON 结构）</summary>
    public object? Value { get; set; }
}

/// <summary>流程业务扩展入参（前端 StartWorkFlowReqData.flowInstanceBizExtBo）</summary>
public class FlowInstanceBizExtBo
{
    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }
}

/// <summary>抄送人（源 FlowCopyBo：userId + 展示名）</summary>
public class FlowCopyUserBo
{
    /// <summary>用户 id</summary>
    public string? UserId { get; set; }

    /// <summary>用户账号/名称（前端 userName）</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称（前端 nickName）</summary>
    public string? NickName { get; set; }
}

/// <summary>发起流程返回（源 StartProcessReturnDTO：流程实例 id + 首个待办 id）</summary>
public class FlowStartVo
{
    /// <summary>流程实例 id</summary>
    public long ProcessInstanceId { get; set; }

    /// <summary>申请节点待办 id（前端据此打开办理弹窗）</summary>
    public long? TaskId { get; set; }
}
