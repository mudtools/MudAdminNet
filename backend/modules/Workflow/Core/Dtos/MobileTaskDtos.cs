namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>移动端任务只读投影；不包含设计器 schema、节点扩展与 PC 按钮权限。</summary>
public sealed class MobileTaskDetailVo
{
    /// <summary>待办任务 id；已办/抄送为原待办 id</summary>
    public long Id { get; set; }

    /// <summary>兼容列表字段的待办任务 id</summary>
    public long TaskId { get; set; }

    public long DefinitionId { get; set; }

    public long InstanceId { get; set; }

    public string? DefinitionVersion { get; set; }

    public string? FlowName { get; set; }

    public string? FlowCode { get; set; }

    public string? BusinessId { get; set; }

    public string? BusinessCode { get; set; }

    public string? BusinessTitle { get; set; }

    public string? Title { get; set; }

    public string? NodeCode { get; set; }

    public string? NodeName { get; set; }

    public int? NodeType { get; set; }

    /// <summary>兼容视图的在线表单标识</summary>
    public string? FormCustom { get; set; }

    /// <summary>兼容视图的在线表单 id；不返回业务组件路由</summary>
    public string? FormPath { get; set; }

    public string? FlowStatus { get; set; }

    public string? FlowTaskStatus { get; set; }

    public DateTime? CreateTime { get; set; }

    /// <summary>任务更新时间；已办为办结时间</summary>
    public DateTime? UpdateTime { get; set; }

    public long? CreateBy { get; set; }

    public string? CreateByName { get; set; }

    /// <summary>
    /// 抄送未读（规范字段）：与列表 <c>FlowTaskVo.CcUnread</c>、前端 <c>WorkflowTaskRecord.ccUnread</c> 同名同义，移动端统一只读该字段。
    /// </summary>
    public bool CcUnread { get; set; }

    /// <summary>抄送未读（已废弃别名）：值与 <see cref="CcUnread"/> 恒等，仅为兼容旧客户端保留。</summary>
    public bool Unread { get; set; }

    /// <summary>
    /// 抄送已读接口 <c>POST /workflow/task/ccRead/{hisTaskId}</c> 的路径参数：本详情对应抄送行的 <c>flow_cc.his_task_id</c>；无对应抄送行为 null（JSON 省略）；已读后仍返回以便幂等重放。
    /// </summary>
    public long? HisTaskId { get; set; }

    /// <summary>待办乐观锁版本；已办/抄送为 0，不可办理</summary>
    public int Version { get; set; }

    public bool ReadOnly { get; set; }

    public string? InvalidReason { get; set; }

    public IReadOnlyList<MobileTaskActionVo> Actions { get; set; } = [];

    /// <summary>兼容移动端动作字段</summary>
    public IReadOnlyList<MobileTaskActionVo> AvailableActions { get; set; } = [];

    public IReadOnlyList<MobileFormSectionVo> FormSections { get; set; } = [];

    /// <summary>剔除隐藏字段后的表单值</summary>
    public IReadOnlyDictionary<string, object?> FormValues { get; set; } = new Dictionary<string, object?>();

    /// <summary>字段路径或标题到移动端可见模式；editable/required 统一为 readonly</summary>
    public IReadOnlyDictionary<string, string> FieldPermissions { get; set; } = new Dictionary<string, string>();

    public IReadOnlyList<MobileAttachmentVo> Attachments { get; set; } = [];

    public IReadOnlyList<MobileTimelineItemVo> Timeline { get; set; } = [];
}

/// <summary>
/// 移动端可执行动作；只下发服务端判定可用的动作，动作缺席即不可用，前端不得自行推断。
/// 动作编码与写入接口：approve/reject → completeTask；transfer → transferTask；addSignature → addSignature；
/// reductionSignature → reductionSignature；claim → claimTask/{taskId}。
/// </summary>
public sealed class MobileTaskActionVo
{
    /// <summary>动作编码：approve/reject/transfer/addSignature/reductionSignature/claim</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>动作类型；与编码同值，供前端按类型归并按钮</summary>
    public string Type { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// 是否可执行：actions 只收录可用动作故当前恒为 true；保留该字段供前端显式读取服务端判定。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 提交时请求体必非空的字段名（不含 taskId 与可选 message）：transfer=["userId"]；addSignature/reductionSignature=["userIds"]；其余为空。
    /// </summary>
    public IReadOnlyList<string> RequiredFields { get; set; } = [];

    /// <summary>候选目标；仅转办/加签/减签返回，同意/驳回/认领不返回</summary>
    public IReadOnlyList<MobileTransferTargetVo>? Targets { get; set; }
}

/// <summary>移动端动作候选目标（转办/加签/减签），转办与加签范围限定为当前用户直属部门。</summary>
public sealed class MobileTransferTargetVo
{
    /// <summary>目标用户 id</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>目标用户姓名</summary>
    public string UserName { get; set; } = string.Empty;
}

/// <summary>移动端只读表单分区。</summary>
public sealed class MobileFormSectionVo
{
    /// <summary>分区标题</summary>
    public string? Title { get; set; }

    /// <summary>字段列表</summary>
    public IReadOnlyList<MobileFormFieldVo> Fields { get; set; } = [];
}

/// <summary>移动端只读表单字段。</summary>
public sealed class MobileFormFieldVo
{
    /// <summary>字段标题</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>展示值</summary>
    public object? Value { get; set; }
}

/// <summary>移动端附件。</summary>
public sealed class MobileAttachmentVo
{
    /// <summary>OSS id</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>附件名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>附件地址</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>附件大小；系统 OSS 未保存该值时为空</summary>
    public long? Size { get; set; }
}

/// <summary>移动端办理轨迹。</summary>
public sealed class MobileTimelineItemVo
{
    /// <summary>动作说明</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>办理人姓名</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>审批意见</summary>
    public string? Comment { get; set; }

    /// <summary>发生时间</summary>
    public DateTime? Time { get; set; }
}