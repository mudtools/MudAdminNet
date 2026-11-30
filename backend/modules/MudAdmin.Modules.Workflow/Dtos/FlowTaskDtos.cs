using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程任务视图（对应源 FlowTaskVo；待办/抄送列表共用）</summary>
public class FlowTaskVo
{
    /// <summary>任务ID（抄送列表为历史任务ID）</summary>
    public long Id { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>业务id</summary>
    public string? BusinessId { get; set; }

    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型</summary>
    public int NodeType { get; set; }

    /// <summary>节点种类（approval/cc/recipient/automation；仅任务详情回填）</summary>
    public string? NodeKind { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径（任务节点优先，回退流程定义）</summary>
    public string? FormPath { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程版本</summary>
    public string? Version { get; set; }

    /// <summary>任务实体版本（用于办理时的乐观锁校验）</summary>
    public int? TaskVersion { get; set; }

    /// <summary>流程状态（实例维度）</summary>
    public string? FlowStatus { get; set; }

    /// <summary>流程状态名称（字典 wf_business_status）</summary>
    [Translation(TranslationType.DictLabel, Mapper = nameof(FlowStatus), DictType = "wf_business_status")]
    public string? FlowStatusName { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>流程分类名称（翻译回填）</summary>
    [Translation(Domain.WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]
    public string? CategoryName { get; set; }

    /// <summary>办理人类型（flow_task_user.type）</summary>
    public string? Type { get; set; }

    /// <summary>办理人 id 串（逗号分隔）</summary>
    public string? AssigneeIds { get; set; }

    /// <summary>办理人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(AssigneeIds))]
    public string? AssigneeNames { get; set; }

    /// <summary>抄送人 id</summary>
    public string? ProcessedBy { get; set; }

    /// <summary>抄送人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(ProcessedBy))]
    public string? ProcessedByName { get; set; }

    /// <summary>流程签署比例值</summary>
    public string? NodeRatio { get; set; }

    /// <summary>申请人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>申请人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }

    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>按钮权限（节点 ext 的 ButtonPermissionEnum，前端据此渲染操作按钮）</summary>
    public IReadOnlyList<string>? ButtonList { get; set; }

    /// <summary>抄送人列表（节点抄送配置；本端 node_config 未启用时为空）</summary>
    public IReadOnlyList<FlowCopyVo>? CopyList { get; set; }

    /// <summary>节点自定义参数（节点 ext 的 VariablesEnum，key=value 解析）</summary>
    public IReadOnlyDictionary<string, string>? VarList { get; set; }

    /// <summary>是否申请人节点（申请人节点不校验办理人）</summary>
    public bool ApplyNode { get; set; }

    /// <summary>是否可认领（节点为候选池兜底且当前无办理人）</summary>
    public bool Claimable { get; set; }

    /// <summary>抄送是否未读（仅「我的抄送」列表回填）</summary>
    public bool CcUnread { get; set; }

    /// <summary>绑定快照原文（读模型内部回填 FormCustom/FormPath，不对外输出）</summary>
    [JsonIgnore]
    public string? FormBindingSnapshot { get; set; }
}

/// <summary>流程任务查询条件（对应源 FlowTaskBo；beginTime/endTime 由 params[beginTime] 绑定）</summary>
public class FlowTaskBo
{
    /// <summary>关键字（模糊匹配流程名称/编码、业务编码/标题、当前节点名称）</summary>
    public string? Keyword { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>流程实例id</summary>
    public long? InstanceId { get; set; }

    /// <summary>流程状态</summary>
    public string? FlowStatus { get; set; }

    /// <summary>申请人id集合</summary>
    public long[]? CreateByIds { get; set; }

    /// <summary>开始时间（params[beginTime]）</summary>
    public DateTime? BeginTime { get; set; }

    /// <summary>结束时间（params[endTime]）</summary>
    public DateTime? EndTime { get; set; }
}

/// <summary>流程历史任务视图（对应源 FlowHisTaskVo：已办列表与办理轨迹）</summary>
public class FlowHisTaskVo
{
    /// <summary>历史任务主键（运行中任务为任务主键）</summary>
    public long Id { get; set; }

    /// <summary>创建时间（任务开始时间）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间（审批完成时间）</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>任务id</summary>
    public long TaskId { get; set; }

    /// <summary>协作方式（none/transfer/delegate/add_signer/remove_signer）</summary>
    public string? CooperateType { get; set; }

    /// <summary>协作方式展示名</summary>
    public string? CooperateTypeName { get; set; }

    /// <summary>业务id</summary>
    public string? BusinessId { get; set; }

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

    /// <summary>审批人 id 串</summary>
    public string? Approver { get; set; }

    /// <summary>审批人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(Approver))]
    public string? ApproverName { get; set; }

    /// <summary>协作人</summary>
    public string? Collaborator { get; set; }

    /// <summary>跳转类型（PASS/REJECT/NONE）</summary>
    public string? SkipType { get; set; }

    /// <summary>流程状态（实例维度）</summary>
    public string? FlowStatus { get; set; }

    /// <summary>任务状态（pending/pass/back/invalid/copy…）</summary>
    public string? FlowTaskStatus { get; set; }

    /// <summary>流程状态名称（字典 wf_business_status）</summary>
    [Translation(TranslationType.DictLabel, Mapper = nameof(FlowStatus), DictType = "wf_business_status")]
    public string? FlowStatusName { get; set; }

    /// <summary>审批意见</summary>
    public string? Message { get; set; }

    /// <summary>业务详情（业务对象 json）</summary>
    public string? Ext { get; set; }

    /// <summary>申请人 id</summary>
    public long? CreateBy { get; set; }

    /// <summary>申请人姓名（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>流程分类名称（翻译回填）</summary>
    [Translation(Domain.WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]
    public string? CategoryName { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程版本</summary>
    public string? Version { get; set; }

    /// <summary>运行时长（创建到办结）</summary>
    public string? RunDuration { get; set; }

    /// <summary>业务编码</summary>
    public string? BusinessCode { get; set; }

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>字段变更明细（本次留痕与上一条带快照的留痕对比；首次留痕为空）</summary>
    public IReadOnlyList<FlowHisTaskFieldChangeVo> FieldChanges { get; set; } = [];

    /// <summary>绑定快照原文（读模型内部回填 FormCustom/FormPath，不对外输出）</summary>
    [JsonIgnore]
    public string? FormBindingSnapshot { get; set; }
}

/// <summary>办理留痕字段变更（按表单字段路径展示旧值/新值，值已格式化为展示文本）</summary>
public class FlowHisTaskFieldChangeVo
{
    /// <summary>字段路径（子表单为 parent.child）</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>字段标题（表单元数据缺失时回退字段路径）</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>变更前展示值（字段为本次新增时为 null）</summary>
    public string? OldValue { get; set; }

    /// <summary>变更后展示值（字段为本次删除时为 null）</summary>
    public string? NewValue { get; set; }
}

/// <summary>抄送人（对应源 FlowCopyVo）</summary>
public class FlowCopyVo
{
    /// <summary>用户id</summary>
    public long UserId { get; set; }
}

/// <summary>查询下一节点入参（对应源 FlowNextNodeBo：任务 id + 流程变量）</summary>
public class FlowNextNodeBo
{
    /// <summary>任务 id</summary>
    public long? TaskId { get; set; }

    /// <summary>流程变量（覆盖实例变量的临时值，用于条件试算）</summary>
    public Dictionary<string, object?>? Variables { get; set; }
}

/// <summary>流程节点视图（对应源 warm-flow Node：下一节点/可退回节点下拉）</summary>
public class WorkflowNodeVo
{
    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>节点类型（0开始 1中间 2结束 3互斥 4并行 5包容）</summary>
    public int NodeType { get; set; }

    /// <summary>权限标识（办理人表达式）</summary>
    public string? PermissionFlag { get; set; }

    /// <summary>签署比例</summary>
    public string? NodeRatio { get; set; }

    /// <summary>任意跳转节点编码（固定驳回节点）</summary>
    public string? AnyNodeSkip { get; set; }

    /// <summary>表单是否自定义</summary>
    public string? FormCustom { get; set; }

    /// <summary>表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>节点扩展属性</summary>
    public string? Ext { get; set; }
}

/// <summary>任务办理人（对应源 UserDTO 的最小子集：userId + 昵称）</summary>
public class WorkflowTaskUserVo
{
    /// <summary>用户id</summary>
    public long UserId { get; set; }

    /// <summary>昵称</summary>
    public string? NickName { get; set; }
}
