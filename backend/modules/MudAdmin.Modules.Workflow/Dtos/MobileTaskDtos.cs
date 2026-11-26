namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>移动端任务只读投影；不包含设计器 schema、节点扩展与 PC 按钮权限。</summary>
public sealed class MobileTaskDetailVo
{
    /// <summary>待办任务 id；已办/抄送为原待办 id</summary>
    public long Id { get; set; }

    /// <summary>兼容列表字段的待办任务 id</summary>
    public long TaskId { get; set; }

    /// <summary>流程定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例 id</summary>
    public long InstanceId { get; set; }

    /// <summary>流程定义版本快照</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>业务 id</summary>
    public string? BusinessId { get; set; }

    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>移动端标题</summary>
    public string? Title { get; set; }

    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型</summary>
    public int? NodeType { get; set; }

    /// <summary>兼容视图的在线表单标识</summary>
    public string? FormCustom { get; set; }

    /// <summary>兼容视图的在线表单 id；不返回业务组件路由</summary>
    public string? FormPath { get; set; }

    /// <summary>实例流程状态</summary>
    public string? FlowStatus { get; set; }

    /// <summary>任务状态</summary>
    public string? FlowTaskStatus { get; set; }

    /// <summary>任务创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>任务更新时间；已办为办结时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>发起人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>发起人姓名</summary>
    public string? CreateByName { get; set; }

    /// <summary>抄送未读</summary>
    public bool Unread { get; set; }

    /// <summary>待办乐观锁版本；已办/抄送为 0，不可办理</summary>
    public int Version { get; set; }

    /// <summary>是否只读</summary>
    public bool ReadOnly { get; set; }

    /// <summary>不可办理原因</summary>
    public string? InvalidReason { get; set; }

    /// <summary>服务端计算可用动作</summary>
    public IReadOnlyList<MobileTaskActionVo> Actions { get; set; } = [];

    /// <summary>兼容移动端动作字段</summary>
    public IReadOnlyList<MobileTaskActionVo> AvailableActions { get; set; } = [];

    /// <summary>只读表单分区</summary>
    public IReadOnlyList<MobileFormSectionVo> FormSections { get; set; } = [];

    /// <summary>剔除隐藏字段后的表单值</summary>
    public IReadOnlyDictionary<string, object?> FormValues { get; set; } = new Dictionary<string, object?>();

    /// <summary>字段路径或标题到移动端可见模式；editable/required 统一为 readonly</summary>
    public IReadOnlyDictionary<string, string> FieldPermissions { get; set; } = new Dictionary<string, string>();

    /// <summary>当前可见表单附件</summary>
    public IReadOnlyList<MobileAttachmentVo> Attachments { get; set; } = [];

    /// <summary>精简办理轨迹</summary>
    public IReadOnlyList<MobileTimelineItemVo> Timeline { get; set; } = [];
}

/// <summary>移动端可执行动作；标签仅用于展示，写入仍由服务端重新校验。</summary>
public sealed class MobileTaskActionVo
{
    /// <summary>动作编码</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>动作类型</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>展示名称</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>转办目标；仅转办动作返回</summary>
    public IReadOnlyList<MobileTransferTargetVo>? Targets { get; set; }
}

/// <summary>业务端转办目标，范围限定为当前用户直属部门。</summary>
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