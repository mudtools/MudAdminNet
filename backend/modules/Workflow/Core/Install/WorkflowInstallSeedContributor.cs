using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.Workflow.Install;

/// <summary>
/// 工作流安装种子：流程分类、SpEL 表达式，以及模块菜单/按钮/字典与自助授权范围。
/// 菜单与字典由核心统一落库并参与角色授权；分类、表达式与演示行各自使用统一编码段。
/// 示例流程/表单/单据等演示数据集中在 <see cref="WorkflowDemoSeed"/>，只在显式导入演示数据时写入。
/// </summary>
public sealed class WorkflowInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "Workflow";

    public int Order => 100;

    /// <summary>
    /// 工作流主键段：菜单块 [1761400000000022000, 1761400000000023000)，
    /// 字典块为模块字典基线 +1000 ~ +2000（避开 DocumentLibrary 的 0~1000）；该段禁止其他模块复用。
    /// </summary>
    public SeedIdRange? IdRange => new(
        1761400000000022000L,
        1761400000000023000L,
        InstallSeedIdRanges.ModuleDictStart + 1000L,
        InstallSeedIdRanges.ModuleDictStart + 2000L);

    private const long WorkflowDirId = 1761400000000022116L;
    private const long TaskDirId = 1761400000000022118L;
    private const long WorkflowMonitorDirId = 1761400000000022130L;
    private const long TaskWaitingMenuId = 1761400000000022131L;
    private const long WorkflowProcessDirId = 1761400000000022201L;
    private const long WorkflowFormCenterDirId = 1761400000000022202L;
    private const long WorkflowPlatformDirId = 1761400000000022203L;

    /// <summary>"仅本人"演示角色可用的自助入口（与核心授权策略配合）。</summary>
    private static readonly long[] SelfServiceMenuIds =
    [
        TaskDirId,
        1761400000000022119L, // 我的待办
        1761400000000022129L, // 我发起的
        1761400000000022132L, // 我的已办
        1761400000000022133L, // 我的抄送
        1761400000000022189L, // 请假查询
        1761400000000022190L, // 请假导出
        1761400000000022191L, // 请假详情
        1761400000000022192L, // 请假新增
        1761400000000022193L, // 请假修改
        1761400000000022194L, // 请假删除
        1761400000000022160L, // 待办任务修改（申请人提交自己的申请任务）
        1761400000000022159L, // 流程实例撤销（申请人撤销自己的申请，引擎侧校验 CreateBy 归属）
        1761400000000022179L, // 个人实例查询（详情与轨迹仍由参与人守卫限制）
        1761400000000022178L  // 发起流程（在线表单发起）
    ];

    /// <summary>模块声明的工作流菜单、字典与自助授权范围；由核心统一落库与授权。</summary>
    public ModuleSeedData GetSeedData() => new(
        BuildMenus(),
        BuildDictTypes(),
        BuildDictData(),
        Array.Empty<ConfigSeed>(),
        SelfServiceMenuIds);

    private static List<MenuSeed> BuildMenus()
    {
        var menus = new List<MenuSeed>
        {
            // 一级菜单
            new(WorkflowDirId, 0, "工作流", 20, "M", "workflow", null, null, "mdi:workflow-outline", I18nKey: "menu.workflow.root", Group: "business"),
            // 个人作业树归业务域：管理端不再出现，业务端与 APP 复用
            new(TaskDirId, 0, "我的任务", 8, "M", "task", null, null, "carbon:task-approved",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.root"),

            // 工作流分组目录（隐藏页保持挂在工作流根下，URL 不变）
            new(WorkflowProcessDirId, WorkflowDirId, "流程管理", 1, "M", "process", null, null, "material-symbols:account-tree-outline", I18nKey: "menu.workflow.process.root"),
            new(WorkflowFormCenterDirId, WorkflowDirId, "表单中心", 2, "M", "formCenter", null, null, "fluent:form-24-regular", I18nKey: "menu.workflow.formCenter.root"),
            new(WorkflowMonitorDirId, WorkflowDirId, "运行监控", 3, "M", "runtime", null, null, "icon-park-outline:monitor", I18nKey: "menu.workflow.runtime.root"),
            new(WorkflowPlatformDirId, WorkflowDirId, "平台能力", 4, "M", "platform", null, null, "material-symbols:extension-outline", I18nKey: "menu.workflow.platform.root"),
            new(1761400000000022200L, WorkflowDirId, "流程设计", 90, "C", "design/index", "workflow/processDefinition/design", "workflow:definition:edit", "fluent-mdl2:flow", Hidden: true, I18nKey: "menu.workflow.design"),
            new(1761400000000022171L, WorkflowDirId, "表单设计", 91, "C", "formDesign/index", "workflow/form/design", "workflow:form:edit", "#", Hidden: true, I18nKey: "menu.workflow.formDesign"),
            new(1761400000000022184L, WorkflowDirId, "表单详情", 92, "C", "formDetail/index", "workflow/form/detail", "workflow:form:query", "#", Hidden: true, I18nKey: "menu.workflow.formDetail"),

            // 流程管理
            new(1761400000000022120L, WorkflowProcessDirId, "流程定义", 1, "C", "definition", "workflow/processDefinition/index", "workflow:definition:list", "fluent-mdl2:build-definition", I18nKey: "menu.workflow.process.definition"),
            new(1761400000000022122L, WorkflowProcessDirId, "流程分类", 2, "C", "category", "workflow/category/index", "workflow:category:list", "tabler:category-plus", I18nKey: "menu.workflow.process.category"),

            // 表单中心
            new(1761400000000022170L, WorkflowFormCenterDirId, "表单库", 1, "C", "library", "workflow/form/index", "workflow:form:list", "fluent:form-24-regular", I18nKey: "menu.workflow.formCenter.library"),
            new(1761400000000022185L, WorkflowFormCenterDirId, "表单数据", 2, "C", "data", "workflow/form/data", "workflow:form:data:list", "fluent:data-bar-vertical-ascending-24-regular", I18nKey: "menu.workflow.formCenter.data"),

            // 运行监控
            new(1761400000000022121L, WorkflowMonitorDirId, "流程实例", 1, "C", "instance", "workflow/processInstance/index", "workflow:instance:list", "ri:instance-line", I18nKey: "menu.workflow.runtime.instance"),
            // 范围隔离码：与个人待办 workflow:task:list 分离，避免普通员工翻看全公司审批
            new(TaskWaitingMenuId, WorkflowMonitorDirId, "全部任务", 2, "C", "allTask", "workflow/task/allTaskWaiting", "workflow:task:all", "ri:todo-line", I18nKey: "menu.workflow.runtime.allTask"),
            // 事件等待运维页：补种子前控制器已声明 workflow:eventWait:*，普通角色无法被授予导致端点恒 403
            new(1761400000000022161L, WorkflowMonitorDirId, "事件等待", 3, "C", "eventWait", "workflow/eventWait/index", "workflow:eventWait:list", "lucide:timer", I18nKey: "menu.workflow.runtime.eventWait"),
            new(1761400000000022340L, WorkflowMonitorDirId, "监控看板", 4, "C", "dashboard", "workflow/monitor/index", "workflow:monitor:overview", "mdi:chart-box-outline", I18nKey: "menu.workflow.runtime.dashboard"),

            // 平台能力
            new(1761400000000022310L, WorkflowPlatformDirId, "流程触发器", 1, "C", "trigger", "workflow/trigger/index", "workflow:trigger:list", "material-symbols:webhook", I18nKey: "menu.workflow.platform.trigger"),
            new(1761400000000022320L, WorkflowPlatformDirId, "流程连接器", 2, "C", "connector", "workflow/connector/index", "workflow:connector:list", "material-symbols:api", I18nKey: "menu.workflow.platform.connector"),
            new(1761400000000022330L, WorkflowPlatformDirId, "打印模板", 3, "C", "print", "workflow/print/index", "workflow:print:list", "mdi:printer-outline", I18nKey: "menu.workflow.platform.print"),
            new(1761400000000022301L, WorkflowPlatformDirId, "流程表达式", 4, "C", "spel", "workflow/spel/index", "workflow:spel:list", "material-symbols:regular-expression-rounded", I18nKey: "menu.workflow.platform.spel"),
            new(1761400000000022350L, WorkflowPlatformDirId, "委托代理", 5, "C", "delegate", "workflow/delegate/index", "workflow:delegate:list", "mdi:account-switch-outline", I18nKey: "menu.workflow.platform.delegate"),

            // 我的任务（发起置顶）
            new(1761400000000022178L, TaskDirId, "发起流程", 1, "C", "start", "workflow/start/index", "workflow:task:start", "lucide:play-circle",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.start"),
            new(1761400000000022129L, TaskDirId, "我发起的", 2, "C", "myDocument", "workflow/task/myDocument", "workflow:instance:currentList", "ic:round-launch",
                Domain: MenuSeed.BizDomain, Mobile: false, I18nKey: "menu.task.myDocument"),
            new(1761400000000022119L, TaskDirId, "我的待办", 3, "C", "taskWaiting", "workflow/task/taskWaiting", "workflow:task:list", "ri:todo-line",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.todo"),
            new(1761400000000022132L, TaskDirId, "我的已办", 4, "C", "taskFinish", "workflow/task/taskFinish", "workflow:task:list", "material-symbols:cloud-done-outline-rounded",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.done"),
            new(1761400000000022133L, TaskDirId, "我的抄送", 5, "C", "taskCopyList", "workflow/task/taskCopyList", "workflow:task:list", "mdi:cc-outline",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.cc")
        };

        static MenuSeed Button(long id, long parentId, string name, string perms, int order, bool demo = false) =>
            new(id, parentId, name, order, "F", string.Empty, null, perms, "#", Demo: demo);

        menus.AddRange(
        [
            // 流程分类
            Button(1761400000000022123L, 1761400000000022122L, "流程分类查询", "workflow:category:query", 1),
            Button(1761400000000022124L, 1761400000000022122L, "流程分类新增", "workflow:category:add", 2),
            Button(1761400000000022125L, 1761400000000022122L, "流程分类修改", "workflow:category:edit", 3),
            Button(1761400000000022126L, 1761400000000022122L, "流程分类删除", "workflow:category:remove", 4),
            Button(1761400000000022127L, 1761400000000022122L, "流程分类导出", "workflow:category:export", 5),
            // 流程定义
            Button(1761400000000022144L, 1761400000000022120L, "流程定义查询", "workflow:definition:query", 1),
            Button(1761400000000022145L, 1761400000000022120L, "流程定义新增", "workflow:definition:add", 2),
            Button(1761400000000022146L, 1761400000000022120L, "流程定义修改", "workflow:definition:edit", 3),
            Button(1761400000000022147L, 1761400000000022120L, "流程定义删除", "workflow:definition:remove", 4),
            Button(1761400000000022148L, 1761400000000022120L, "流程定义导出", "workflow:definition:export", 5),
            Button(1761400000000022149L, 1761400000000022120L, "流程定义导入", "workflow:definition:import", 6),
            Button(1761400000000022150L, 1761400000000022120L, "流程定义发布", "workflow:definition:publish", 7),
            Button(1761400000000022151L, 1761400000000022120L, "流程定义复制", "workflow:definition:copy", 8),
            Button(1761400000000022152L, 1761400000000022120L, "流程定义激活/挂起", "workflow:definition:active", 9),
            Button(1761400000000022188L, 1761400000000022120L, "流程发起范围", "workflow:definition:scope", 10),
            // 流程实例
            Button(1761400000000022153L, 1761400000000022121L, "流程实例查询", "workflow:instance:query", 1),
            Button(1761400000000022154L, 1761400000000022121L, "流程变量查询", "workflow:instance:variableQuery", 2),
            Button(1761400000000022155L, 1761400000000022121L, "流程变量修改", "workflow:instance:variable", 3),
            Button(1761400000000022156L, 1761400000000022121L, "流程实例激活/挂起", "workflow:instance:active", 4),
            Button(1761400000000022157L, 1761400000000022121L, "流程实例删除", "workflow:instance:remove", 5),
            Button(1761400000000022158L, 1761400000000022121L, "流程实例作废", "workflow:instance:invalid", 6),
            Button(1761400000000022159L, 1761400000000022129L, "流程实例撤销", "workflow:instance:cancel", 7),
            Button(1761400000000022167L, 1761400000000022121L, "流程实例导出", "workflow:instance:export", 8),
            Button(1761400000000022169L, 1761400000000022121L, "流程实例迁移", "workflow:instance:intervene", 9),
            // 流程表达式
            Button(1761400000000022302L, 1761400000000022301L, "流程表达式查询", "workflow:spel:query", 1),
            Button(1761400000000022303L, 1761400000000022301L, "流程表达式新增", "workflow:spel:add", 2),
            Button(1761400000000022304L, 1761400000000022301L, "流程表达式修改", "workflow:spel:edit", 3),
            Button(1761400000000022305L, 1761400000000022301L, "流程表达式删除", "workflow:spel:remove", 4),
            // 个人办理按钮归业务域；全部任务仅保留管理端查看权限
            Button(1761400000000022160L, 1761400000000022119L, "待办任务修改", "workflow:task:edit", 1),
            Button(1761400000000022179L, 1761400000000022119L, "个人实例查询", "workflow:instance:query", 2),
            Button(1761400000000022164L, TaskWaitingMenuId, "全部待办查看", "workflow:task:all", 3),
            // 批量审批 UI 只在「我的待办」出现，按钮随之挂到该菜单下（权限码不变）
            Button(1761400000000022168L, 1761400000000022119L, "我的待办-批量审批", "workflow:task:batch", 3),
            // 事件等待（运维）：投递/扫描同样挂在运维菜单下，避免按钮挂在一级目录上导致授权树层级混乱
            Button(1761400000000022162L, 1761400000000022161L, "事件等待查询", "workflow:eventWait:query", 1),
            Button(1761400000000022163L, 1761400000000022161L, "事件手动触发", "workflow:eventWait:trigger", 2),
            Button(1761400000000022165L, 1761400000000022161L, "消息投递", "workflow:event:message", 3),
            Button(1761400000000022166L, 1761400000000022161L, "定时扫描", "workflow:event:scan", 4),
            // 表单库
            Button(1761400000000022172L, 1761400000000022170L, "表单查询", "workflow:form:query", 1),
            Button(1761400000000022173L, 1761400000000022170L, "表单新增", "workflow:form:add", 2),
            Button(1761400000000022174L, 1761400000000022170L, "表单修改", "workflow:form:edit", 3),
            Button(1761400000000022175L, 1761400000000022170L, "表单删除", "workflow:form:remove", 4),
            Button(1761400000000022176L, 1761400000000022170L, "表单发布/失效", "workflow:form:publish", 5),
            Button(1761400000000022177L, 1761400000000022170L, "表单复制", "workflow:form:copy", 6),
            Button(1761400000000022181L, 1761400000000022170L, "表单分类新增", "workflow:form:category:add", 7),
            Button(1761400000000022182L, 1761400000000022170L, "表单分类修改", "workflow:form:category:edit", 8),
            Button(1761400000000022183L, 1761400000000022170L, "表单分类删除", "workflow:form:category:remove", 9),
            // 表单数据（单据）
            Button(1761400000000022186L, 1761400000000022185L, "单据查询", "workflow:form:data:query", 1),
            Button(1761400000000022187L, 1761400000000022185L, "单据导出", "workflow:form:data:export", 2),
            // 请假示例仅保留接口权限，不生成可视菜单
            new(1761400000000022189L, TaskDirId, "请假查询", 6, "F", string.Empty, null, "workflow:leave:list", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000022190L, TaskDirId, "请假导出", 7, "F", string.Empty, null, "workflow:leave:export", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000022191L, TaskDirId, "请假详情", 8, "F", string.Empty, null, "workflow:leave:query", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000022192L, TaskDirId, "请假新增", 9, "F", string.Empty, null, "workflow:leave:add", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000022193L, TaskDirId, "请假修改", 10, "F", string.Empty, null, "workflow:leave:edit", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000022194L, TaskDirId, "请假删除", 11, "F", string.Empty, null, "workflow:leave:remove", "#", Domain: MenuSeed.BizDomain),
            // 流程触发器
            Button(1761400000000022311L, 1761400000000022310L, "触发器查询", "workflow:trigger:query", 1),
            Button(1761400000000022312L, 1761400000000022310L, "触发器新增", "workflow:trigger:add", 2),
            Button(1761400000000022313L, 1761400000000022310L, "触发器修改", "workflow:trigger:edit", 3),
            Button(1761400000000022314L, 1761400000000022310L, "触发器删除", "workflow:trigger:remove", 4),
            Button(1761400000000022315L, 1761400000000022310L, "触发记录查询", "workflow:trigger:records", 5),
            // 流程连接器
            Button(1761400000000022321L, 1761400000000022320L, "连接器查询", "workflow:connector:query", 1),
            Button(1761400000000022322L, 1761400000000022320L, "连接器新增", "workflow:connector:add", 2),
            Button(1761400000000022323L, 1761400000000022320L, "连接器修改", "workflow:connector:edit", 3),
            Button(1761400000000022324L, 1761400000000022320L, "连接器删除", "workflow:connector:remove", 4),
            Button(1761400000000022325L, 1761400000000022320L, "连接器测试", "workflow:connector:test", 5),
            // 打印模板
            Button(1761400000000022331L, 1761400000000022330L, "模板查询", "workflow:print:query", 1),
            Button(1761400000000022332L, 1761400000000022330L, "模板新增", "workflow:print:add", 2),
            Button(1761400000000022333L, 1761400000000022330L, "模板修改", "workflow:print:edit", 3),
            Button(1761400000000022334L, 1761400000000022330L, "模板删除", "workflow:print:remove", 4),
            Button(1761400000000022335L, 1761400000000022330L, "模板打印", "workflow:print:render", 5),
            // 委托代理
            Button(1761400000000022351L, 1761400000000022350L, "委托查询", "workflow:delegate:query", 1),
            Button(1761400000000022352L, 1761400000000022350L, "委托新增", "workflow:delegate:add", 2),
            Button(1761400000000022353L, 1761400000000022350L, "委托修改", "workflow:delegate:edit", 3),
            Button(1761400000000022354L, 1761400000000022350L, "委托删除", "workflow:delegate:remove", 4)
        ]);

        return menus;
    }

    // 字典段内偏移：类型占 +1000~+1099，数据占 +1100~+1999，全部落在工作流声明的字典块内。
    private static List<DictTypeSeed> BuildDictTypes() =>
    [
        new(InstallSeedIdRanges.ModuleDictStart + 1000L, "流程业务状态", "wf_business_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 1001L, "流程任务状态", "wf_task_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 1002L, "请假类型", "leave_type", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1003L, "表单类型", "wf_form_type"),
        new(InstallSeedIdRanges.ModuleDictStart + 1004L, "表单发布状态", "wf_form_publish_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 1005L, "触发器来源类型", "wf_trigger_source"),
        new(InstallSeedIdRanges.ModuleDictStart + 1006L, "连接器凭据类型", "wf_connector_credential"),
        new(InstallSeedIdRanges.ModuleDictStart + 1007L, "触发器执行状态", "wf_trigger_record_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 1008L, "打印模板引擎", "wf_print_engine"),
        new(InstallSeedIdRanges.ModuleDictStart + 1009L, "事件等待状态", "wf_event_wait_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 1010L, "事件类型", "wf_event_type"),
        // 移动端任务列表范围（待办/抄送/已办），取值与 FlowTaskController 的 kind 一致
        new(InstallSeedIdRanges.ModuleDictStart + 1011L, "任务列表范围", "wf_task_scope"),
        // 流程定义/实例激活状态，取值与 WorkflowActivityStatus 对齐（1=激活 0=挂起）
        new(InstallSeedIdRanges.ModuleDictStart + 1012L, "流程激活状态", "wf_activity_status")
    ];

    private static List<DictDataSeed> BuildDictData() =>
    [
        new(InstallSeedIdRanges.ModuleDictStart + 1100L, "wf_business_status", "草稿", "draft", 1, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1101L, "wf_business_status", "待审核", "waiting", 2, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1102L, "wf_business_status", "已退回", "back", 3, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1103L, "wf_business_status", "已撤销", "cancel", 4, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1104L, "wf_business_status", "已完成", "finish", 5, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1105L, "wf_business_status", "已作废", "invalid", 6, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1106L, "wf_business_status", "已终止", "termination", 7, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1110L, "wf_task_status", "待审批", "pending", 1, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1111L, "wf_task_status", "审批通过", "pass", 2, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1112L, "wf_task_status", "自动通过", "auto_pass", 3, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1113L, "wf_task_status", "已退回", "back", 4, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1114L, "wf_task_status", "已失效", "invalid", 5, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1115L, "wf_task_status", "已抄送", "copy", 6, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1116L, "wf_task_status", "已撤销", "cancel", 7, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1117L, "wf_task_status", "已转办", "transfer", 8, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1118L, "wf_task_status", "已委派", "depute", 9, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1119L, "wf_task_status", "已加签", "add_signature", 10, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1120L, "wf_task_status", "已减签", "reduction_signature", 11, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1121L, "wf_task_status", "已终止", "termination", 12, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1122L, "wf_task_status", "审批中", "approval", 13, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1123L, "wf_task_status", "已跳转", "jump", 14, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1130L, "leave_type", "事假", "1", 1, "info", Default: true, Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1131L, "leave_type", "病假", "2", 2, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1132L, "leave_type", "年假", "3", 3, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1133L, "leave_type", "调休", "4", 4, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1134L, "leave_type", "婚假", "5", 5, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1135L, "leave_type", "产假", "6", 6, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1136L, "leave_type", "丧假", "7", 7, "info", Demo: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1140L, "wf_form_type", "内置表单", "0", 1, "primary", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1141L, "wf_form_type", "业务表单", "1", 2, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1142L, "wf_form_publish_status", "未发布", "0", 1, "info", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1143L, "wf_form_publish_status", "已发布", "1", 2, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1144L, "wf_form_publish_status", "已失效", "9", 3, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1150L, "wf_trigger_source", "Webhook", "WEBHOOK", 1, "primary", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1151L, "wf_trigger_source", "定时器", "TIMER", 2, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1152L, "wf_trigger_source", "领域事件", "EVENT", 3, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1160L, "wf_connector_credential", "无凭据", "NONE", 1, "info", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1161L, "wf_connector_credential", "API Key", "API_KEY", 2, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1162L, "wf_connector_credential", "Bearer", "BEARER", 3, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1163L, "wf_connector_credential", "Basic", "BASIC", 4, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1164L, "wf_connector_credential", "HMAC-SHA256", "HMAC", 5, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1170L, "wf_trigger_record_status", "等待发起", "PENDING", 1, "info", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1171L, "wf_trigger_record_status", "发起成功", "SUCCESS", 2, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1172L, "wf_trigger_record_status", "已忽略", "IGNORED", 3, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1173L, "wf_trigger_record_status", "发起失败", "FAILED", 4, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1180L, "wf_print_engine", "Word 模板", "WORD", 1, "primary", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1181L, "wf_print_engine", "HTML 模板", "HTML", 2, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1182L, "wf_event_wait_status", "待触发", "WAITING", 1, "info", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1183L, "wf_event_wait_status", "重试中", "RETRY", 2, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1184L, "wf_event_wait_status", "执行中", "RUNNING", 3, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1185L, "wf_event_wait_status", "已取消", "CANCELLED", 4, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1186L, "wf_event_wait_status", "已死", "DEAD", 5, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1187L, "wf_event_type", "消息启动", "MESSAGE_START", 1, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 1188L, "wf_event_type", "定时启动", "TIMER_START", 2, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1189L, "wf_event_type", "定时捕获", "TIMER_CATCH", 3, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1190L, "wf_event_type", "消息捕获", "MESSAGE_CATCH", 4, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1191L, "wf_event_type", "消息抛出", "MESSAGE_THROW", 5, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1192L, "wf_event_type", "定时边界", "TIMER_BOUNDARY", 6, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1193L, "wf_event_type", "任务超时", "TIMER_TASK", 7, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1194L, "wf_event_type", "消息边界", "MESSAGE_BOUNDARY", 8, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1195L, "wf_event_type", "终止结束", "TERMINATE_END", 9, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1196L, "wf_event_type", "消息结束", "MESSAGE_END", 10, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 1197L, "wf_event_type", "错误捕获", "ERROR_CATCH", 11, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 1198L, "wf_event_type", "错误边界", "ERROR_BOUNDARY", 12, "danger"),
        // 任务列表范围：待办/抄送/已办与移动端路由 kind 一一对应，文案由字典统一维护
        new(InstallSeedIdRanges.ModuleDictStart + 1200L, "wf_task_scope", "待办", "wait", 1, "warning"),
        new(InstallSeedIdRanges.ModuleDictStart + 1201L, "wf_task_scope", "抄送", "copy", 2, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 1202L, "wf_task_scope", "已办", "done", 3, "success"),
        // 注意方向：1=激活、0=挂起，与系统内其他「0=正常」的状态列相反，取值勿改
        new(InstallSeedIdRanges.ModuleDictStart + 1203L, "wf_activity_status", "激活", "1", 1, "success", Default: true),
        new(InstallSeedIdRanges.ModuleDictStart + 1204L, "wf_activity_status", "挂起", "0", 2, "danger")
    ];

    public async Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SuperAdminUserId;
        var createDept = 1761000000000000103L;

        var categories = BuildCategories(now, createBy, createDept);
        var categoryIds = categories.Select(c => c.CategoryId).ToArray();
        var existingCategoryIds = await seed.QueryKeysAsync<FlowCategory, long>(
            c => categoryIds.Contains(c.CategoryId), c => c.CategoryId, ct: cancellationToken);
        var existingCategorySet = existingCategoryIds.ToHashSet();
        var newCategories = categories.Where(c => !existingCategorySet.Contains(c.CategoryId)).ToList();
        if (newCategories.Count > 0)
        {
            await seed.InsertAsync(newCategories, cancellationToken);
        }

        var spels = BuildSpels(now, createBy, createDept);
        var spelIds = spels.Select(s => s.Id).ToArray();
        var existingSpelIds = await seed.QueryKeysAsync<FlowSpel, long>(
            s => spelIds.Contains(s.Id), s => s.Id, ct: cancellationToken);
        var existingSpelSet = existingSpelIds.ToHashSet();
        var newSpels = spels.Where(s => !existingSpelSet.Contains(s.Id)).ToList();
        if (newSpels.Count > 0)
        {
            await seed.InsertAsync(newSpels, cancellationToken);
        }

        return $"工作流种子 {newCategories.Count} 个分类、{newSpels.Count} 个表达式";
    }

    /// <summary>
    /// 演示数据：示例流程、内置表单与单据、触发器与连接器（见 <see cref="WorkflowDemoSeed"/>）。
    /// 只在安装勾选演示或管理端手工导入时写入，运行期自动补种不会调用，
    /// 避免用户删除演示数据后又被复活。
    /// </summary>
    public async Task<string?> SeedDemoAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        => await WorkflowDemoSeed.SeedAsync(seed, cancellationToken);

    // 分类使用工作流业务数据段 17623…1000~1012（DocumentLibrary 占用 17623…3000 起，勿跨模块复用）。
    private static List<FlowCategory> BuildCategories(DateTime now, long createBy, long createDept) =>
    [
        Category(1762300000000001000L, 0, "0", "OA审批", 0, now, createBy, createDept),
        Category(1762300000000001001L, 1762300000000001000L, "0,1762300000000001000", "假勤管理", 0, now, createBy, createDept),
        Category(1762300000000001002L, 1762300000000001000L, "0,1762300000000001000", "人事管理", 1, now, createBy, createDept),
        Category(1762300000000001003L, 1762300000000001001L, "0,1762300000000001000,1762300000000001001", "请假", 0, now, createBy, createDept),
        Category(1762300000000001004L, 1762300000000001001L, "0,1762300000000001000,1762300000000001001", "出差", 1, now, createBy, createDept),
        Category(1762300000000001005L, 1762300000000001001L, "0,1762300000000001000,1762300000000001001", "加班", 2, now, createBy, createDept),
        Category(1762300000000001006L, 1762300000000001001L, "0,1762300000000001000,1762300000000001001", "换班", 3, now, createBy, createDept),
        Category(1762300000000001007L, 1762300000000001001L, "0,1762300000000001000,1762300000000001001", "外出", 4, now, createBy, createDept),
        Category(1762300000000001008L, 1762300000000001002L, "0,1762300000000001000,1762300000000001002", "转正", 1, now, createBy, createDept),
        Category(1762300000000001009L, 1762300000000001002L, "0,1762300000000001000,1762300000000001002", "离职", 2, now, createBy, createDept),
        // 财务管理：费用报销 / 采购申请（演示流程挂在子分类下，分类本身常驻，便于用户自建同类流程）
        Category(1762300000000001010L, 1762300000000001000L, "0,1762300000000001000", "财务管理", 2, now, createBy, createDept),
        Category(1762300000000001011L, 1762300000000001010L, "0,1762300000000001000,1762300000000001010", "报销", 0, now, createBy, createDept),
        Category(1762300000000001012L, 1762300000000001010L, "0,1762300000000001000,1762300000000001010", "采购", 1, now, createBy, createDept)
    ];

    private static FlowCategory Category(long id, long parentId, string ancestors, string name, int order,
        DateTime now, long createBy, long createDept) => new()
        {
            CategoryId = id,
            ParentId = parentId,
            Ancestors = ancestors,
            CategoryName = name,
            OrderNum = order,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        };

    // SpEL 表达式使用 17624…1000 起的独立业务数据段，与分类段分开避免混用。
    private static List<FlowSpel> BuildSpels(DateTime now, long createBy, long createDept) =>
    [
        new()
        {
            Id = 1762400000000001000L,
            ComponentName = "spelRuleComponent",
            MethodName = "selectDeptLeaderById",
            MethodParams = "initiatorDeptId",
            ViewSpel = "#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}",
            Remark = "根据部门id获取部门负责人",
            Status = FlowSpel.StatusNormal,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        },
        new()
        {
            Id = 1762400000000001001L,
            ComponentName = null,
            MethodName = null,
            MethodParams = "initiator",
            ViewSpel = "${initiator}",
            Remark = "流程发起人",
            Status = FlowSpel.StatusNormal,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        }
    ];
}
