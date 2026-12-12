namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>发起流程入参（对应源 startWorkFlow：flowCode/definitionId + 业务 id + 流程变量）</summary>
public class FlowStartBo
{
    /// <summary>流程编码（与 DefinitionId 二选一，优先 DefinitionId）</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程定义 id（指定版本时使用）</summary>
    public long? DefinitionId { get; set; }

    /// <summary>发起页加载到的设计修订号，过期时拒绝发起</summary>
    public string? ExpectedRevision { get; set; }

    /// <summary>业务 id（业务表主键字符串）</summary>
    public string? BusinessId { get; set; }

    /// <summary>业务编码（列表展示与业务检索）</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题（列表展示）</summary>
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

    /// <summary>附件 id（源 CompleteTaskBo.fileId，落历史任务 ext）</summary>
    public string? FileId { get; set; }

    /// <summary>抄送人（源 flowCopyList；办理/退回后写入抄送历史与 flow_cc 接收行）</summary>
    public List<FlowCopyUserBo>? FlowCopyList { get; set; }

    /// <summary>下一步办理人（key=节点编码，value=用户 id 逗号串；转成 pass:/back: 变量）</summary>
    public Dictionary<string, string>? AssigneeMap { get; set; }

    /// <summary>通知方式（源 messageType，随流程变量透出给监听器）</summary>
    public List<string>? MessageType { get; set; }

    /// <summary>通知内容（源 notice，随流程变量透出给监听器）</summary>
    public string? Notice { get; set; }
}

/// <summary>批量审批入参：逐条通过，消息统一写入各条历史任务意见</summary>
public class FlowBatchApproveBo
{
    /// <summary>待办任务 id 集合</summary>
    public List<long>? TaskIds { get; set; }

    /// <summary>审批意见（可选，统一写入每条办理记录）</summary>
    public string? Message { get; set; }
}

/// <summary>批量审批结果：成功条数 + 失败明细（失败项已回滚，成功项已提交）</summary>
public class FlowBatchApproveVo
{
    /// <summary>成功办理条数</summary>
    public int SuccessCount { get; set; }

    /// <summary>失败明细（含任务 id、节点名称与原因）</summary>
    public List<FlowBatchApproveFailureVo> Failures { get; set; } = [];
}

/// <summary>批量审批单条失败明细</summary>
public class FlowBatchApproveFailureVo
{
    /// <summary>任务 id</summary>
    public long TaskId { get; set; }

    /// <summary>节点名称（任务已不存在时为空）</summary>
    public string? NodeName { get; set; }

    /// <summary>失败原因（用户可见中文）</summary>
    public string Reason { get; set; } = string.Empty;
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

    /// <summary>移动只读办理：忽略请求体表单值，服务端沿用实例当前表单数据后重新校验</summary>
    public bool PreserveFormData { get; set; }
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

/// <summary>强制跳转入参（本端新增端点 POST /workflow/task/jump）：管理员把当前待办直接推到指定审批节点</summary>
public class FlowJumpBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>目标节点编码（必须是当前流程定义中的中间节点，且不能是当前节点）</summary>
    public string? NodeCode { get; set; }

    /// <summary>跳转说明（写入历史轨迹）</summary>
    public string? Message { get; set; }
}

/// <summary>复活已结束实例入参（本端新增端点 POST /workflow/instance/revive）</summary>
public class FlowReviveBo
{
    /// <summary>流程实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>复活落点节点编码（为空时回到实例结束前所在节点，非审批节点则回退到申请人节点）</summary>
    public string? NodeCode { get; set; }

    /// <summary>复活说明</summary>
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

/// <summary>业务发起页只读上下文：最新已发布且激活的定义及其设计修订号</summary>
public sealed class FlowStartContextVo
{
    /// <summary>流程定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>设计修订号（全局 JSON 按字符串传输，提交时原样回传）</summary>
    public string DesignRevision { get; set; } = "0";

    /// <summary>流程编码</summary>
    public string FlowCode { get; set; } = string.Empty;
}

/// <summary>发起流程返回（源 StartProcessReturnDTO：流程实例 id + 首个待办 id）</summary>
public class FlowStartVo
{
    /// <summary>流程实例 id</summary>
    public long ProcessInstanceId { get; set; }

    /// <summary>发起后首个真实待办任务 id（申请任务已完成，前端据此打开办理弹窗/跳转待办）</summary>
    public long? TaskId { get; set; }
}
