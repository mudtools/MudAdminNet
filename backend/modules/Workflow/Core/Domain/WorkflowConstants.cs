namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>流程业务状态：落库 flow_instance.flow_status，字典类型 wf_business_status，前端按字典回显。</summary>
public static class WorkflowStatus
{
    public const string Cancel = "cancel";

    public const string Draft = "draft";

    public const string Waiting = "waiting";

    public const string Finish = "finish";

    public const string Invalid = "invalid";

    public const string Back = "back";

    public const string Termination = "termination";

    /// <summary>运行中实例状态</summary>
    public static readonly string[] Running = [Draft, Waiting, Back];

    /// <summary>已结束实例状态（撤销同样是终态）</summary>
    public static readonly string[] Finished = [Finish, Invalid, Termination, Cancel];
}

public static class WorkflowTaskStatus
{
    public const string Pending = "pending";

    /// <summary>审批中（协作类动作留痕的任务状态）</summary>
    public const string Approval = "approval";

    public const string Pass = "pass";

    public const string AutoPass = "auto_pass";

    public const string Back = "back";

    public const string Invalid = "invalid";

    public const string TakeBack = "take_back";

    public const string Copy = "copy";

    public const string Cancel = "cancel";

    public const string Transfer = "transfer";

    public const string Depute = "depute";

    public const string AddSignature = "add_signature";

    public const string ReductionSignature = "reduction_signature";

    public const string Termination = "termination";

    /// <summary>强制跳转（管理员干预：当前待办被跳过，流程落到指定节点）</summary>
    public const string Jump = "jump";
}

/// <summary>节点类型（0开始 1中间 2结束 3互斥网关 4并行网关 5包容网关）</summary>
public static class WorkflowNodeType
{
    public const int Start = 0;

    public const int Between = 1;

    public const int End = 2;

    public const int Serial = 3;

    public const int Parallel = 4;

    public const int Inclusive = 5;
}

public static class WorkflowSkipType
{
    public const string Pass = "PASS";

    public const string Reject = "REJECT";

    public const string None = "NONE";

    /// <summary>强制跳转（管理员干预）</summary>
    public const string Jump = "JUMP";
}

/// <summary>发布状态（0未发布 1已发布 9已失效）</summary>
public static class WorkflowPublishStatus
{
    public const int Unpublished = 0;

    public const int Published = 1;

    public const int Expired = 9;
}

/// <summary>激活状态（0挂起 1激活）</summary>
public static class WorkflowActivityStatus
{
    public const int Suspended = 0;

    public const int Active = 1;
}

/// <summary>任务办理人类型（flow_task_user.type：1审批人 2转办人 3委托人；抄送人统一落 flow_cc）</summary>
public static class WorkflowUserType
{
    public const string Approver = "APPROVER";

    public const string Transfer = "TRANSFER";

    public const string Delegate = "DELEGATE";
}

/// <summary>工作流模块常量（翻译类型键、字典类型、流程变量名）</summary>
public static class WorkflowConstants
{
    /// <summary>流程分类 id → 名称的翻译类型键</summary>
    public const string CategoryIdToName = "flow_category_id_to_name";

    /// <summary>业务状态字典类型</summary>
    public const string BusinessStatusDict = "wf_business_status";

    /// <summary>任务状态字典类型</summary>
    public const string TaskStatusDict = "wf_task_status";

    /// <summary>流程发起人变量名</summary>
    public const string Initiator = "initiator";

    /// <summary>发起人部门 id 变量名</summary>
    public const string InitiatorDeptId = "initiatorDeptId";

    /// <summary>业务 id 变量名</summary>
    public const string BusinessId = "businessId";

    /// <summary>流程定义版本号起始值</summary>
    public const string InitialVersion = "1";

    /// <summary>设计器模型：仅支持 MIMIC，保存/导入/发布/复制统一归一，其它值显式拒绝。</summary>
    public const string DesignerModelMimic = "MIMIC";

    /// <summary>我的抄送页路由（抄送站内消息跳转目标）</summary>
    public const string TaskCopyPath = "/workflow/task/taskCopyList";

    /// <summary>我的待办页路由（待办站内消息跳转目标）</summary>
    public const string TaskWaitingPath = "/workflow/task/taskWaiting";

    /// <summary>通知方式：站内信</summary>
    public const string MessageTypeSystem = "1";

    /// <summary>节点扩展属性：审批按钮权限多选键（ext 中的 code）</summary>
    public const string ExtButtonPermission = "ButtonPermissionEnum";

    /// <summary>节点扩展属性：允许自审（manager/deptLeader/level:* 解析时保留发起人本人；值为 true/1 生效）</summary>
    public const string ExtAllowSelfApprove = "AllowSelfApprove";

    /// <summary>未配置 <see cref="ExtButtonPermission"/> 时的回退默认集（与设计器默认勾选一致）：仅驳回/抄送/终止/附件，其余须显式开启。</summary>
    public static readonly IReadOnlyList<string> DefaultButtonPermissions = ["copy", "back", "termination", "file"];
}

public static class WorkflowMessages
{
    public const string DefinitionNotFound = "流程定义不存在!";

    /// <summary>流程编码是版本族身份，创建后不可修改（更新与设计器保存共用同一不变量）</summary>
    public const string FlowCodeImmutable = "流程编码创建后不可修改，请复制为新流程后再调整编码";

    public const string InstanceNotFound = "流程实例获取失败!";

    /// <summary>流程定义已开启过审批任务</summary>
    public const string ExistStartTask = "流程定义已开启过审批任务，不可操作!";

    public const string NotDrawFlow = "未绘制流程图，不可发布";

    public const string LostStartNode = "流程缺少开始节点!";

    /// <summary>开始节点超过 1 个</summary>
    public const string MultiStartNode = "开始节点不能超过1个!";

    public const string SameNodeCode = "同一流程中节点编码重复!";

    /// <summary>节点编码缺失</summary>
    public const string LostNodeCode = "节点编码缺失";

    /// <summary>开始或中间节点必须绘制跳转线</summary>
    public const string MustSkip = "开始或者中间节点必须画跳转线";

    /// <summary>开始节点跳转条件超过 1 个</summary>
    public const string MultiStartSkip = "节点流转条件不能超过1个!";

    public const string LostDestNode = "目标节点为空!";

    /// <summary>目标节点编码不存在</summary>
    public const string NullNodeCode = "目标节点编码不存在!";

    /// <summary>中间节点重复跳转</summary>
    public const string SameConditionValue = "中间节点，同一个节点不能有相同跳转类型，跳转同一个目标节点!";

    /// <summary>互斥网关重复跳转条件</summary>
    public const string SameConditionNode = "互斥网关，同一个节点不能有相同跳转条件，跳转同一个目标节点!";

    /// <summary>并行网关重复目标节点</summary>
    public const string SameDestNode = "并行网关，同一个节点不能跳转同一个目标节点!";

    /// <summary>不可同时跳转多个中间节点</summary>
    public const string MultiSkipBetween = "不可同时通过或者退回到多个中间节点，必须先流转到网关节点!";

    public const string UselessSkip = "存在无用跳转";

    public const string DefinitionAlreadyActive = "当前流程定义已经激活";

    public const string DefinitionAlreadySuspended = "当前流程定义已经挂起";

    /// <summary>缺少申请人节点</summary>
    public const string LostApplyNode = "流程定义缺少申请人节点，请检查流程定义配置";

    /// <summary>待办已被他人办理（并发关闭的失败语义）</summary>
    public const string TaskAlreadyDone = "任务已被他人办理，请刷新后重试";

    /// <summary>任意跳转目标不在白名单内</summary>
    public const string TargetNodeNotAllowed = "目标节点不在当前节点的可跳转范围内";

    /// <summary>退回目标不是已办理过的节点</summary>
    public const string BackTargetNotAllowed = "只能退回到已经办理过的节点";

    /// <summary>定义已被实例使用，需复制为新版本</summary>
    public const string DefinitionInUse = "该版本已被流程实例使用，请复制为新版本后修改";

    /// <summary>并行/包容分支汇聚拓扑非法（分散汇聚、汇入互斥网关或未汇聚）</summary>
    public const string ParallelJoinUnsupported =
        "并行/包容网关的各分支必须汇聚到同一个结束节点或同一个并行/包容网关，不能分散汇聚或汇入互斥网关";

    /// <summary>分支存在环路或未汇聚</summary>
    public const string JoinCycleUnsupported = "并行/包容分支存在环路或没有汇聚到同一节点";

    /// <summary>分支不能为空（分支起点直接就是汇聚点）</summary>
    public const string EmptyBranchUnsupported = "并行/包容分支不能为空，至少需要一个审批节点";

    public const string InstanceFinished = "流程已结束，不可再操作";

    /// <summary>顺签只允许配置在审批节点</summary>
    public const string SequenceNodeUnsupported = "顺签(@sequence)只能配置在审批节点上，不能用于开始/结束/网关节点";

    /// <summary>设计器模型不支持（经典画布已移除）</summary>
    public const string DesignerModelUnsupported = "仅支持仿钉钉设计器（MIMIC），经典画布（CLASSICS）已移除";
}
