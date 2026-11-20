namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程业务状态（对应源 BusinessStatusEnum，落库到 flow_instance.flow_status）：
/// 字典类型 wf_business_status 的取值，前端按字典回显。
/// </summary>
public static class WorkflowStatus
{
    /// <summary>已撤销</summary>
    public const string CANCEL = "cancel";

    /// <summary>草稿</summary>
    public const string DRAFT = "draft";

    /// <summary>待审核</summary>
    public const string WAITING = "waiting";

    /// <summary>已完成</summary>
    public const string FINISH = "finish";

    /// <summary>已作废</summary>
    public const string INVALID = "invalid";

    /// <summary>已退回</summary>
    public const string BACK = "back";

    /// <summary>已终止</summary>
    public const string TERMINATION = "termination";

    /// <summary>运行中实例状态（源 BusinessStatusEnum.runningStatus：draft/waiting/back/cancel）</summary>
    public static readonly string[] Running = [DRAFT, WAITING, BACK, CANCEL];

    /// <summary>已结束实例状态（源 BusinessStatusEnum.finishStatus：finish/invalid/termination）</summary>
    public static readonly string[] Finished = [FINISH, INVALID, TERMINATION];
}

/// <summary>流程任务状态（对应源 warm-flow TaskStatus，落库到 flow_task/flow_his_task.flow_status）</summary>
public static class WorkflowTaskStatus
{
    /// <summary>待审批</summary>
    public const string PENDING = "pending";

    /// <summary>审批中（协作类动作留痕的任务状态，源 FlowStatus.APPROVAL）</summary>
    public const string APPROVAL = "approval";

    /// <summary>通过</summary>
    public const string PASS = "pass";

    /// <summary>自动审批</summary>
    public const string AUTO_PASS = "auto_pass";

    /// <summary>退回</summary>
    public const string BACK = "back";

    /// <summary>失效</summary>
    public const string INVALID = "invalid";

    /// <summary>拿回</summary>
    public const string TAKE_BACK = "take_back";

    /// <summary>抄送</summary>
    public const string COPY = "copy";

    /// <summary>取消</summary>
    public const string CANCEL = "cancel";

    /// <summary>转办</summary>
    public const string TRANSFER = "transfer";

    /// <summary>委派</summary>
    public const string DEPUTE = "depute";

    /// <summary>加签</summary>
    public const string ADD_SIGNATURE = "add_signature";

    /// <summary>减签</summary>
    public const string REDUCTION_SIGNATURE = "reduction_signature";

    /// <summary>终止</summary>
    public const string TERMINATION = "termination";
}

/// <summary>节点类型（对应源 NodeType：0开始 1中间 2结束 3互斥网关 4并行网关 5包容网关）</summary>
public static class WorkflowNodeType
{
    /// <summary>开始节点</summary>
    public const int START = 0;

    /// <summary>中间节点</summary>
    public const int BETWEEN = 1;

    /// <summary>结束节点</summary>
    public const int END = 2;

    /// <summary>互斥网关</summary>
    public const int SERIAL = 3;

    /// <summary>并行网关</summary>
    public const int PARALLEL = 4;

    /// <summary>包容网关</summary>
    public const int INCLUSIVE = 5;
}

/// <summary>跳转类型（对应源 SkipType）</summary>
public static class WorkflowSkipType
{
    /// <summary>审批通过</summary>
    public const string PASS = "PASS";

    /// <summary>退回</summary>
    public const string REJECT = "REJECT";

    /// <summary>无动作</summary>
    public const string NONE = "NONE";
}

/// <summary>发布状态（对应源 PublishStatus：0未发布 1已发布 9已失效）</summary>
public static class WorkflowPublishStatus
{
    /// <summary>未发布</summary>
    public const int UNPUBLISHED = 0;

    /// <summary>已发布</summary>
    public const int PUBLISHED = 1;

    /// <summary>已失效</summary>
    public const int EXPIRED = 9;
}

/// <summary>激活状态（对应源 ActivityStatus：0挂起 1激活）</summary>
public static class WorkflowActivityStatus
{
    /// <summary>挂起</summary>
    public const int SUSPENDED = 0;

    /// <summary>激活</summary>
    public const int ACTIVE = 1;
}

/// <summary>任务办理人类型（flow_user.type，对应源 UserType：1审批人 2转办人 3委托人 4抄送人）</summary>
public static class WorkflowUserType
{
    /// <summary>待办任务的审批人</summary>
    public const string APPROVER = "1";

    /// <summary>待办任务的转办人</summary>
    public const string TRANSFER = "2";

    /// <summary>待办任务的委托人</summary>
    public const string DEPUTE = "3";

    /// <summary>待办任务的抄送人</summary>
    public const string COPY = "4";
}

/// <summary>工作流模块常量（翻译类型键、字典类型、流程变量名）</summary>
public static class WorkflowConstants
{
    /// <summary>流程分类 id → 名称的翻译类型键（源 FlowConstant.CATEGORY_ID_TO_NAME）</summary>
    public const string CATEGORY_ID_TO_NAME = "flow_category_id_to_name";

    /// <summary>业务状态字典类型（源 wf_business_status）</summary>
    public const string BUSINESS_STATUS_DICT = "wf_business_status";

    /// <summary>任务状态字典类型（源 wf_task_status）</summary>
    public const string TASK_STATUS_DICT = "wf_task_status";

    /// <summary>流程发起人变量名</summary>
    public const string INITIATOR = "initiator";

    /// <summary>发起人部门 id 变量名</summary>
    public const string INITIATOR_DEPT_ID = "initiatorDeptId";

    /// <summary>业务 id 变量名</summary>
    public const string BUSINESS_ID = "businessId";

    /// <summary>流程定义版本号起始值</summary>
    public const string INITIAL_VERSION = "1";

    /// <summary>
    /// 设计器模型：仿钉钉（MIMIC）。当前唯一支持的设计器，经典画布（CLASSICS/LogicFlow）已移除；
    /// 保存、导入、发布、复制统一归一为该值，其它值显式拒绝（见 <see cref="WorkflowMessages.DESIGNER_MODEL_UNSUPPORTED"/>）。
    /// </summary>
    public const string DESIGNER_MODEL_MIMIC = "MIMIC";

    /// <summary>我的抄送页路由（源 PATH_TASK_COPY；抄送站内消息跳转目标）</summary>
    public const string TASK_COPY_PATH = "/workflow/task/taskCopyList";

    /// <summary>我的待办页路由（源 PATH_TASK_WAITING；待办站内消息跳转目标）</summary>
    public const string TASK_WAITING_PATH = "/workflow/task/taskWaiting";

    /// <summary>通知方式：站内信（源 MessageTypeEnum.SYSTEM_MESSAGE）</summary>
    public const string MESSAGE_TYPE_SYSTEM = "1";

    /// <summary>节点扩展属性：审批按钮权限多选键（ext 中的 code）</summary>
    public const string EXT_BUTTON_PERMISSION = "ButtonPermissionEnum";

    /// <summary>
    /// 审批节点未配置 <see cref="EXT_BUTTON_PERMISSION"/> 时的回退默认集
    /// （与设计器「权限」页签默认勾选项一致，见 GetNodeExtQueryHandler）。
    /// 只覆盖「驳回/抄送/终止/附件」四项通用能力；加签/减签/转办/委托/弹窗选人仍须显式开启。
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultButtonPermissions = ["copy", "back", "termination", "file"];
}

/// <summary>工作流错误文案（对应源 warm-flow ExceptionCons 与 RuoYi 工作流服务文案）</summary>
public static class WorkflowMessages
{
    /// <summary>流程定义不存在</summary>
    public const string DEFINITION_NOT_FOUND = "流程定义不存在!";

    /// <summary>流程实例获取失败</summary>
    public const string INSTANCE_NOT_FOUND = "流程实例获取失败!";

    /// <summary>流程定义已开启过审批任务</summary>
    public const string EXIST_START_TASK = "流程定义已开启过审批任务，不可操作!";

    /// <summary>未绘制流程图</summary>
    public const string NOT_DRAW_FLOW = "未绘制流程图，不可发布";

    /// <summary>缺少开始节点</summary>
    public const string LOST_START_NODE = "流程缺少开始节点!";

    /// <summary>开始节点超过 1 个</summary>
    public const string MULTI_START_NODE = "开始节点不能超过1个!";

    /// <summary>节点编码重复</summary>
    public const string SAME_NODE_CODE = "同一流程中节点编码重复!";

    /// <summary>节点编码缺失</summary>
    public const string LOST_NODE_CODE = "节点编码缺失";

    /// <summary>开始或中间节点必须绘制跳转线</summary>
    public const string MUST_SKIP = "开始或者中间节点必须画跳转线";

    /// <summary>开始节点跳转条件超过 1 个</summary>
    public const string MULTI_START_SKIP = "节点流转条件不能超过1个!";

    /// <summary>目标节点为空</summary>
    public const string LOST_DEST_NODE = "目标节点为空!";

    /// <summary>目标节点编码不存在</summary>
    public const string NULL_NODE_CODE = "目标节点编码不存在!";

    /// <summary>中间节点重复跳转</summary>
    public const string SAME_CONDITION_VALUE = "中间节点，同一个节点不能有相同跳转类型，跳转同一个目标节点!";

    /// <summary>互斥网关重复跳转条件</summary>
    public const string SAME_CONDITION_NODE = "互斥网关，同一个节点不能有相同跳转条件，跳转同一个目标节点!";

    /// <summary>并行网关重复目标节点</summary>
    public const string SAME_DEST_NODE = "并行网关，同一个节点不能跳转同一个目标节点!";

    /// <summary>不可同时跳转多个中间节点</summary>
    public const string MULTI_SKIP_BETWEEN = "不可同时通过或者退回到多个中间节点，必须先流转到网关节点!";

    /// <summary>存在无用跳转</summary>
    public const string USELESS_SKIP = "存在无用跳转";

    /// <summary>流程定义已激活</summary>
    public const string DEFINITION_ALREADY_ACTIVE = "当前流程定义已经激活";

    /// <summary>流程定义已挂起</summary>
    public const string DEFINITION_ALREADY_SUSPENDED = "当前流程定义已经挂起";

    /// <summary>缺少申请人节点</summary>
    public const string LOST_APPLY_NODE = "流程定义缺少申请人节点，请检查流程定义配置";

    /// <summary>待办已被他人办理（并发关闭的失败语义）</summary>
    public const string TASK_ALREADY_DONE = "任务已被他人办理，请刷新后重试";

    /// <summary>任意跳转目标不在白名单内</summary>
    public const string TARGET_NODE_NOT_ALLOWED = "目标节点不在当前节点的可跳转范围内";

    /// <summary>退回目标不是已办理过的节点</summary>
    public const string BACK_TARGET_NOT_ALLOWED = "只能退回到已经办理过的节点";

    /// <summary>定义已被实例使用，需复制为新版本</summary>
    public const string DEFINITION_IN_USE = "该版本已被流程实例使用，请复制为新版本后修改";

    /// <summary>并行/包容分支汇聚到非结束节点</summary>
    public const string PARALLEL_JOIN_UNSUPPORTED =
        "并行/包容网关的分支只能各自收敛到结束节点，不能汇聚到中间节点；如需统一审批请改为串行网关";

    /// <summary>流程已结束不可再操作</summary>
    public const string INSTANCE_FINISHED = "流程已结束，不可再操作";

    /// <summary>顺签配置不支持</summary>
    public const string SEQUENCE_UNSUPPORTED = "暂不支持顺签(@sequence)配置，请改用或签/会签/票签";

    /// <summary>设计器模型不支持（经典画布已移除）</summary>
    public const string DESIGNER_MODEL_UNSUPPORTED = "仅支持仿钉钉设计器（MIMIC），经典画布（CLASSICS）已移除";
}
