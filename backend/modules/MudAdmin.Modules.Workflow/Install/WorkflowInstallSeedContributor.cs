using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.Workflow.Install;

/// <summary>
/// 工作流安装种子：流程分类、SpEL 表达式、请假示例流程，以及模块菜单/按钮/字典与自助授权范围。
/// 分类/表达式 ID 与源端 ry_workflow.sql 完全一致；菜单与字典由核心统一落库并参与角色授权，
/// 示例流程补齐源端手工导入的 demo_leave，保证安装完成即可在「请假申请」与「流程定义」中看到可运行的流程。
/// </summary>
public sealed class WorkflowInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "Workflow";

    public int Order => 100;

    /// <summary>
    /// 沿用源端 ry_workflow.sql 的既有段位（菜单 11500~12000、字典 2100~2200），
    /// 便于存量 Java 库与 .NET 新装库对账；该段禁止其他模块复用。
    /// </summary>
    public SeedIdRange? IdRange => new(1761400000000011500L, 1761400000000012000L, 2100L, 2200L);

    private const long WorkflowDirId = 1761400000000011616L;
    private const long TaskDirId = 1761400000000011618L;
    private const long WorkflowMonitorDirId = 1761400000000011630L;
    private const long TaskWaitingMenuId = 1761400000000011631L;
    private const long WorkflowProcessDirId = 1761400000000011701L;
    private const long WorkflowFormCenterDirId = 1761400000000011702L;
    private const long WorkflowPlatformDirId = 1761400000000011703L;

    /// <summary>"仅本人"演示角色可用的自助入口（与核心授权策略配合）。</summary>
    private static readonly long[] SelfServiceMenuIds =
    [
        TaskDirId,
        1761400000000011619L, // 我的待办
        1761400000000011629L, // 我发起的
        1761400000000011632L, // 我的已办
        1761400000000011633L, // 我的抄送
        1761400000000011689L, // 请假查询
        1761400000000011690L, // 请假导出
        1761400000000011691L, // 请假详情
        1761400000000011692L, // 请假新增
        1761400000000011693L, // 请假修改
        1761400000000011694L, // 请假删除
        1761400000000011660L, // 待办任务修改（申请人提交自己的申请任务）
        1761400000000011659L, // 流程实例撤销（申请人撤销自己的申请，引擎侧校验 CreateBy 归属）
        1761400000000011679L, // 个人实例查询（详情与轨迹仍由参与人守卫限制）
        1761400000000011678L  // 发起流程（在线表单发起）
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
            new(WorkflowDirId, 0, "工作流", 7, "M", "workflow", null, null, "mdi:workflow-outline", I18nKey: "menu.workflow.root"),
            // 个人作业树归业务域：管理端不再出现，业务端与 APP 复用
            new(TaskDirId, 0, "我的任务", 8, "M", "task", null, null, "carbon:task-approved",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.root"),

            // 工作流分组目录（隐藏页保持挂在工作流根下，URL 不变）
            new(WorkflowProcessDirId, WorkflowDirId, "流程管理", 1, "M", "process", null, null, "material-symbols:account-tree-outline", I18nKey: "menu.workflow.process.root"),
            new(WorkflowFormCenterDirId, WorkflowDirId, "表单中心", 2, "M", "formCenter", null, null, "fluent:form-24-regular", I18nKey: "menu.workflow.formCenter.root"),
            new(WorkflowMonitorDirId, WorkflowDirId, "运行监控", 3, "M", "runtime", null, null, "icon-park-outline:monitor", I18nKey: "menu.workflow.runtime.root"),
            new(WorkflowPlatformDirId, WorkflowDirId, "平台能力", 4, "M", "platform", null, null, "material-symbols:extension-outline", I18nKey: "menu.workflow.platform.root"),
            new(1761400000000011700L, WorkflowDirId, "流程设计", 90, "C", "design/index", "workflow/processDefinition/design", "workflow:definition:edit", "fluent-mdl2:flow", Hidden: true, I18nKey: "menu.workflow.design"),
            new(1761400000000011671L, WorkflowDirId, "表单设计", 91, "C", "formDesign/index", "workflow/form/design", "workflow:form:edit", "#", Hidden: true, I18nKey: "menu.workflow.formDesign"),
            new(1761400000000011684L, WorkflowDirId, "表单详情", 92, "C", "formDetail/index", "workflow/form/detail", "workflow:form:query", "#", Hidden: true, I18nKey: "menu.workflow.formDetail"),

            // 流程管理
            new(1761400000000011620L, WorkflowProcessDirId, "流程定义", 1, "C", "definition", "workflow/processDefinition/index", "workflow:definition:list", "fluent-mdl2:build-definition", I18nKey: "menu.workflow.process.definition"),
            new(1761400000000011622L, WorkflowProcessDirId, "流程分类", 2, "C", "category", "workflow/category/index", "workflow:category:list", "tabler:category-plus", I18nKey: "menu.workflow.process.category"),

            // 表单中心
            new(1761400000000011670L, WorkflowFormCenterDirId, "表单库", 1, "C", "library", "workflow/form/index", "workflow:form:list", "fluent:form-24-regular", I18nKey: "menu.workflow.formCenter.library"),
            new(1761400000000011685L, WorkflowFormCenterDirId, "表单数据", 2, "C", "data", "workflow/form/data", "workflow:form:data:list", "fluent:data-bar-vertical-ascending-24-regular", I18nKey: "menu.workflow.formCenter.data"),

            // 运行监控
            new(1761400000000011621L, WorkflowMonitorDirId, "流程实例", 1, "C", "instance", "workflow/processInstance/index", "workflow:instance:list", "ri:instance-line", I18nKey: "menu.workflow.runtime.instance"),
            // 范围隔离码：与个人待办 workflow:task:list 分离，避免普通员工翻看全公司审批
            new(TaskWaitingMenuId, WorkflowMonitorDirId, "全部任务", 2, "C", "allTask", "workflow/task/allTaskWaiting", "workflow:task:all", "ri:todo-line", I18nKey: "menu.workflow.runtime.allTask"),
            // 事件等待运维页：补种子前控制器已声明 workflow:eventWait:*，普通角色无法被授予导致端点恒 403
            new(1761400000000011661L, WorkflowMonitorDirId, "事件等待", 3, "C", "eventWait", "workflow/eventWait/index", "workflow:eventWait:list", "lucide:timer", I18nKey: "menu.workflow.runtime.eventWait"),
            new(1761400000000011840L, WorkflowMonitorDirId, "监控看板", 4, "C", "dashboard", "workflow/monitor/index", "workflow:monitor:overview", "mdi:chart-box-outline", I18nKey: "menu.workflow.runtime.dashboard"),

            // 平台能力
            new(1761400000000011810L, WorkflowPlatformDirId, "流程触发器", 1, "C", "trigger", "workflow/trigger/index", "workflow:trigger:list", "material-symbols:webhook", I18nKey: "menu.workflow.platform.trigger"),
            new(1761400000000011820L, WorkflowPlatformDirId, "流程连接器", 2, "C", "connector", "workflow/connector/index", "workflow:connector:list", "material-symbols:api", I18nKey: "menu.workflow.platform.connector"),
            new(1761400000000011830L, WorkflowPlatformDirId, "打印模板", 3, "C", "print", "workflow/print/index", "workflow:print:list", "mdi:printer-outline", I18nKey: "menu.workflow.platform.print"),
            new(1761400000000011801L, WorkflowPlatformDirId, "流程表达式", 4, "C", "spel", "workflow/spel/index", "workflow:spel:list", "material-symbols:regular-expression-rounded", I18nKey: "menu.workflow.platform.spel"),
            new(1761400000000011850L, WorkflowPlatformDirId, "委托代理", 5, "C", "delegate", "workflow/delegate/index", "workflow:delegate:list", "mdi:account-switch-outline", I18nKey: "menu.workflow.platform.delegate"),

            // 我的任务（发起置顶）
            new(1761400000000011678L, TaskDirId, "发起流程", 1, "C", "start", "workflow/start/index", "workflow:task:start", "lucide:play-circle",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.start"),
            new(1761400000000011629L, TaskDirId, "我发起的", 2, "C", "myDocument", "workflow/task/myDocument", "workflow:instance:currentList", "ic:round-launch",
                Domain: MenuSeed.BizDomain, Mobile: false, I18nKey: "menu.task.myDocument"),
            new(1761400000000011619L, TaskDirId, "我的待办", 3, "C", "taskWaiting", "workflow/task/taskWaiting", "workflow:task:list", "ri:todo-line",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.todo"),
            new(1761400000000011632L, TaskDirId, "我的已办", 4, "C", "taskFinish", "workflow/task/taskFinish", "workflow:task:list", "material-symbols:cloud-done-outline-rounded",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.done"),
            new(1761400000000011633L, TaskDirId, "我的抄送", 5, "C", "taskCopyList", "workflow/task/taskCopyList", "workflow:task:list", "mdi:cc-outline",
                Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.task.cc")
        };

        static MenuSeed Button(long id, long parentId, string name, string perms, int order, bool demo = false) =>
            new(id, parentId, name, order, "F", string.Empty, null, perms, "#", Demo: demo);

        menus.AddRange(
        [
            // 流程分类
            Button(1761400000000011623L, 1761400000000011622L, "流程分类查询", "workflow:category:query", 1),
            Button(1761400000000011624L, 1761400000000011622L, "流程分类新增", "workflow:category:add", 2),
            Button(1761400000000011625L, 1761400000000011622L, "流程分类修改", "workflow:category:edit", 3),
            Button(1761400000000011626L, 1761400000000011622L, "流程分类删除", "workflow:category:remove", 4),
            Button(1761400000000011627L, 1761400000000011622L, "流程分类导出", "workflow:category:export", 5),
            // 流程定义
            Button(1761400000000011644L, 1761400000000011620L, "流程定义查询", "workflow:definition:query", 1),
            Button(1761400000000011645L, 1761400000000011620L, "流程定义新增", "workflow:definition:add", 2),
            Button(1761400000000011646L, 1761400000000011620L, "流程定义修改", "workflow:definition:edit", 3),
            Button(1761400000000011647L, 1761400000000011620L, "流程定义删除", "workflow:definition:remove", 4),
            Button(1761400000000011648L, 1761400000000011620L, "流程定义导出", "workflow:definition:export", 5),
            Button(1761400000000011649L, 1761400000000011620L, "流程定义导入", "workflow:definition:import", 6),
            Button(1761400000000011650L, 1761400000000011620L, "流程定义发布", "workflow:definition:publish", 7),
            Button(1761400000000011651L, 1761400000000011620L, "流程定义复制", "workflow:definition:copy", 8),
            Button(1761400000000011652L, 1761400000000011620L, "流程定义激活/挂起", "workflow:definition:active", 9),
            Button(1761400000000011688L, 1761400000000011620L, "流程发起范围", "workflow:definition:scope", 10),
            // 流程实例
            Button(1761400000000011653L, 1761400000000011621L, "流程实例查询", "workflow:instance:query", 1),
            Button(1761400000000011654L, 1761400000000011621L, "流程变量查询", "workflow:instance:variableQuery", 2),
            Button(1761400000000011655L, 1761400000000011621L, "流程变量修改", "workflow:instance:variable", 3),
            Button(1761400000000011656L, 1761400000000011621L, "流程实例激活/挂起", "workflow:instance:active", 4),
            Button(1761400000000011657L, 1761400000000011621L, "流程实例删除", "workflow:instance:remove", 5),
            Button(1761400000000011658L, 1761400000000011621L, "流程实例作废", "workflow:instance:invalid", 6),
            Button(1761400000000011659L, 1761400000000011629L, "流程实例撤销", "workflow:instance:cancel", 7),
            Button(1761400000000011667L, 1761400000000011621L, "流程实例导出", "workflow:instance:export", 8),
            Button(1761400000000011669L, 1761400000000011621L, "流程实例迁移", "workflow:instance:intervene", 9),
            // 流程表达式
            Button(1761400000000011802L, 1761400000000011801L, "流程表达式查询", "workflow:spel:query", 1),
            Button(1761400000000011803L, 1761400000000011801L, "流程表达式新增", "workflow:spel:add", 2),
            Button(1761400000000011804L, 1761400000000011801L, "流程表达式修改", "workflow:spel:edit", 3),
            Button(1761400000000011805L, 1761400000000011801L, "流程表达式删除", "workflow:spel:remove", 4),
            // 个人办理按钮归业务域；全部任务仅保留管理端查看权限
            Button(1761400000000011660L, 1761400000000011619L, "待办任务修改", "workflow:task:edit", 1),
            Button(1761400000000011679L, 1761400000000011619L, "个人实例查询", "workflow:instance:query", 2),
            Button(1761400000000011664L, TaskWaitingMenuId, "全部待办查看", "workflow:task:all", 3),
            // 批量审批 UI 只在「我的待办」出现，按钮随之挂到该菜单下（权限码不变）
            Button(1761400000000011668L, 1761400000000011619L, "我的待办-批量审批", "workflow:task:batch", 3),
            // 事件等待（运维）：投递/扫描同样挂在运维菜单下，避免按钮挂在一级目录上导致授权树层级混乱
            Button(1761400000000011662L, 1761400000000011661L, "事件等待查询", "workflow:eventWait:query", 1),
            Button(1761400000000011663L, 1761400000000011661L, "事件手动触发", "workflow:eventWait:trigger", 2),
            Button(1761400000000011665L, 1761400000000011661L, "消息投递", "workflow:event:message", 3),
            Button(1761400000000011666L, 1761400000000011661L, "定时扫描", "workflow:event:scan", 4),
            // 表单库
            Button(1761400000000011672L, 1761400000000011670L, "表单查询", "workflow:form:query", 1),
            Button(1761400000000011673L, 1761400000000011670L, "表单新增", "workflow:form:add", 2),
            Button(1761400000000011674L, 1761400000000011670L, "表单修改", "workflow:form:edit", 3),
            Button(1761400000000011675L, 1761400000000011670L, "表单删除", "workflow:form:remove", 4),
            Button(1761400000000011676L, 1761400000000011670L, "表单发布/失效", "workflow:form:publish", 5),
            Button(1761400000000011677L, 1761400000000011670L, "表单复制", "workflow:form:copy", 6),
            Button(1761400000000011681L, 1761400000000011670L, "表单分类新增", "workflow:form:category:add", 7),
            Button(1761400000000011682L, 1761400000000011670L, "表单分类修改", "workflow:form:category:edit", 8),
            Button(1761400000000011683L, 1761400000000011670L, "表单分类删除", "workflow:form:category:remove", 9),
            // 表单数据（单据）
            Button(1761400000000011686L, 1761400000000011685L, "单据查询", "workflow:form:data:query", 1),
            Button(1761400000000011687L, 1761400000000011685L, "单据导出", "workflow:form:data:export", 2),
            // 请假示例仅保留接口权限，不生成可视菜单
            new(1761400000000011689L, TaskDirId, "请假查询", 6, "F", string.Empty, null, "workflow:leave:list", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000011690L, TaskDirId, "请假导出", 7, "F", string.Empty, null, "workflow:leave:export", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000011691L, TaskDirId, "请假详情", 8, "F", string.Empty, null, "workflow:leave:query", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000011692L, TaskDirId, "请假新增", 9, "F", string.Empty, null, "workflow:leave:add", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000011693L, TaskDirId, "请假修改", 10, "F", string.Empty, null, "workflow:leave:edit", "#", Domain: MenuSeed.BizDomain),
            new(1761400000000011694L, TaskDirId, "请假删除", 11, "F", string.Empty, null, "workflow:leave:remove", "#", Domain: MenuSeed.BizDomain),
            // 流程触发器
            Button(1761400000000011811L, 1761400000000011810L, "触发器查询", "workflow:trigger:query", 1),
            Button(1761400000000011812L, 1761400000000011810L, "触发器新增", "workflow:trigger:add", 2),
            Button(1761400000000011813L, 1761400000000011810L, "触发器修改", "workflow:trigger:edit", 3),
            Button(1761400000000011814L, 1761400000000011810L, "触发器删除", "workflow:trigger:remove", 4),
            Button(1761400000000011815L, 1761400000000011810L, "触发记录查询", "workflow:trigger:records", 5),
            // 流程连接器
            Button(1761400000000011821L, 1761400000000011820L, "连接器查询", "workflow:connector:query", 1),
            Button(1761400000000011822L, 1761400000000011820L, "连接器新增", "workflow:connector:add", 2),
            Button(1761400000000011823L, 1761400000000011820L, "连接器修改", "workflow:connector:edit", 3),
            Button(1761400000000011824L, 1761400000000011820L, "连接器删除", "workflow:connector:remove", 4),
            Button(1761400000000011825L, 1761400000000011820L, "连接器测试", "workflow:connector:test", 5),
            // 打印模板
            Button(1761400000000011831L, 1761400000000011830L, "模板查询", "workflow:print:query", 1),
            Button(1761400000000011832L, 1761400000000011830L, "模板新增", "workflow:print:add", 2),
            Button(1761400000000011833L, 1761400000000011830L, "模板修改", "workflow:print:edit", 3),
            Button(1761400000000011834L, 1761400000000011830L, "模板删除", "workflow:print:remove", 4),
            Button(1761400000000011835L, 1761400000000011830L, "模板打印", "workflow:print:render", 5),
            // 委托代理
            Button(1761400000000011851L, 1761400000000011850L, "委托查询", "workflow:delegate:query", 1),
            Button(1761400000000011852L, 1761400000000011850L, "委托新增", "workflow:delegate:add", 2),
            Button(1761400000000011853L, 1761400000000011850L, "委托修改", "workflow:delegate:edit", 3),
            Button(1761400000000011854L, 1761400000000011850L, "委托删除", "workflow:delegate:remove", 4)
        ]);

        return menus;
    }

    private static List<DictTypeSeed> BuildDictTypes() =>
    [
        new(2100, "流程业务状态", "wf_business_status"),
        new(2101, "流程任务状态", "wf_task_status"),
        new(2102, "请假类型", "leave_type", Demo: true),
        new(2103, "表单类型", "wf_form_type"),
        new(2104, "表单发布状态", "wf_form_publish_status"),
        new(2105, "触发器来源类型", "wf_trigger_source"),
        new(2106, "连接器凭据类型", "wf_connector_credential"),
        new(2107, "触发器执行状态", "wf_trigger_record_status"),
        new(2108, "打印模板引擎", "wf_print_engine")
    ];

    private static List<DictDataSeed> BuildDictData() =>
    [
        new(2110, "wf_business_status", "草稿", "draft", 1, "info"),
        new(2111, "wf_business_status", "待审核", "waiting", 2, "primary"),
        new(2112, "wf_business_status", "已退回", "back", 3, "warning"),
        new(2113, "wf_business_status", "已撤销", "cancel", 4, "info"),
        new(2114, "wf_business_status", "已完成", "finish", 5, "success"),
        new(2115, "wf_business_status", "已作废", "invalid", 6, "danger"),
        new(2116, "wf_business_status", "已终止", "termination", 7, "danger"),
        new(2120, "wf_task_status", "待审批", "pending", 1, "primary"),
        new(2121, "wf_task_status", "审批通过", "pass", 2, "success"),
        new(2122, "wf_task_status", "自动通过", "auto_pass", 3, "success"),
        new(2123, "wf_task_status", "已退回", "back", 4, "warning"),
        new(2124, "wf_task_status", "已失效", "invalid", 5, "info"),
        new(2125, "wf_task_status", "已抄送", "copy", 6, "info"),
        new(2126, "wf_task_status", "已撤销", "cancel", 7, "info"),
        new(2127, "wf_task_status", "已转办", "transfer", 8, "info"),
        new(2128, "wf_task_status", "已委派", "depute", 9, "info"),
        new(2129, "wf_task_status", "已加签", "add_signature", 10, "info"),
        new(2130, "wf_task_status", "已减签", "reduction_signature", 11, "info"),
        new(2131, "wf_task_status", "已终止", "termination", 12, "danger"),
        new(2132, "wf_task_status", "审批中", "approval", 13, "primary"),
        new(2133, "wf_task_status", "已跳转", "jump", 14, "info"),
        new(2140, "leave_type", "事假", "1", 1, "info", Default: true, Demo: true),
        new(2141, "leave_type", "病假", "2", 2, "info", Demo: true),
        new(2142, "leave_type", "年假", "3", 3, "info", Demo: true),
        new(2143, "leave_type", "调休", "4", 4, "info", Demo: true),
        new(2144, "leave_type", "婚假", "5", 5, "info", Demo: true),
        new(2145, "leave_type", "产假", "6", 6, "info", Demo: true),
        new(2146, "leave_type", "丧假", "7", 7, "info", Demo: true),
        new(2150, "wf_form_type", "内置表单", "0", 1, "primary", Default: true),
        new(2151, "wf_form_type", "业务表单", "1", 2, "info"),
        new(2152, "wf_form_publish_status", "未发布", "0", 1, "info", Default: true),
        new(2153, "wf_form_publish_status", "已发布", "1", 2, "success"),
        new(2154, "wf_form_publish_status", "已失效", "9", 3, "danger"),
        new(2160, "wf_trigger_source", "Webhook", "WEBHOOK", 1, "primary", Default: true),
        new(2161, "wf_trigger_source", "定时器", "TIMER", 2, "info"),
        new(2162, "wf_trigger_source", "领域事件", "EVENT", 3, "success"),
        new(2170, "wf_connector_credential", "无凭据", "NONE", 1, "info", Default: true),
        new(2171, "wf_connector_credential", "API Key", "API_KEY", 2, "primary"),
        new(2172, "wf_connector_credential", "Bearer", "BEARER", 3, "primary"),
        new(2173, "wf_connector_credential", "Basic", "BASIC", 4, "warning"),
        new(2174, "wf_connector_credential", "HMAC-SHA256", "HMAC", 5, "danger"),
        new(2180, "wf_trigger_record_status", "等待发起", "PENDING", 1, "info", Default: true),
        new(2181, "wf_trigger_record_status", "发起成功", "SUCCESS", 2, "success"),
        new(2182, "wf_trigger_record_status", "已忽略", "IGNORED", 3, "warning"),
        new(2183, "wf_trigger_record_status", "发起失败", "FAILED", 4, "danger"),
        new(2190, "wf_print_engine", "Word 模板", "WORD", 1, "primary", Default: true),
        new(2191, "wf_print_engine", "HTML 模板", "HTML", 2, "info")
    ];

    private const long DemoDefinitionId = 900001L;
    private const string DemoFlowCode = "demo_leave";
    private const string LeaveCategoryId = "1762300000000000101";
    private const string ManagerExt =
        "[{\"code\":\"ButtonPermissionEnum\",\"value\":\"back,copy,file,termination,pop,trust,transfer,addSign,subSign\"},{\"code\":\"VariablesEnum\",\"value\":\"leaveDays,leaveType\"}]";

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
    /// 演示数据：请假示例流程（定义/节点/跳转）。只在安装勾选演示或管理端手工导入时写入，
    /// 运行期自动补种不会调用，避免用户删除示例流程后又被复活。
    /// </summary>
    public async Task<string?> SeedDemoAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return await SeedDemoFlowAsync(seed, now, SystemConstants.SuperAdminUserId, 1761000000000000103L,
            cancellationToken);
    }

    private static List<FlowCategory> BuildCategories(DateTime now, long createBy, long createDept) =>
    [
        Category(1762300000000000100L, 0, "0", "OA审批", 0, now, createBy, createDept),
        Category(1762300000000000101L, 1762300000000000100L, "0,1762300000000000100", "假勤管理", 0, now, createBy, createDept),
        Category(1762300000000000102L, 1762300000000000100L, "0,1762300000000000100", "人事管理", 1, now, createBy, createDept),
        Category(1762300000000000103L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "请假", 0, now, createBy, createDept),
        Category(1762300000000000104L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "出差", 1, now, createBy, createDept),
        Category(1762300000000000105L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "加班", 2, now, createBy, createDept),
        Category(1762300000000000106L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "换班", 3, now, createBy, createDept),
        Category(1762300000000000107L, 1762300000000000101L, "0,1762300000000000100,1762300000000000101", "外出", 4, now, createBy, createDept),
        Category(1762300000000000108L, 1762300000000000102L, "0,1762300000000000100,1762300000000000102", "转正", 1, now, createBy, createDept),
        Category(1762300000000000109L, 1762300000000000102L, "0,1762300000000000100,1762300000000000102", "离职", 2, now, createBy, createDept)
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

    private static List<FlowSpel> BuildSpels(DateTime now, long createBy, long createDept) =>
    [
        new()
        {
            Id = 1762400000000000001L,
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
            Id = 1762400000000000002L,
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

    /// <summary>
    /// 写入请假示例流程：定义、节点、跳转按固定 ID 分别幂等补齐，
    /// 避免安装中断后重跑时出现"定义已存在但节点/跳转缺失"导致流程不可用。
    /// 若 demo_leave 已由用户自行创建（ID 与本种子不一致），保留用户数据不做改动；
    /// 已被逻辑删除的示例流程（定义/节点/跳转）在显式导入时恢复，避免固定主键重复插入。
    /// </summary>
    private static async Task<string> SeedDemoFlowAsync(ISeedDataAccess seed, DateTime now, long createBy,
        long createDept, CancellationToken cancellationToken)
    {
        // 含逻辑删除行：显式导入演示数据时，"删掉的示例流程"应当恢复
        var definitions = await seed.QueryAsync<FlowDefinition>(
            d => d.Id == DemoDefinitionId || d.FlowCode == DemoFlowCode, includeDeleted: true,
            ct: cancellationToken);
        var active = definitions.FirstOrDefault(d => d.DelFlag == "0");
        if (active is not null && active.Id != DemoDefinitionId)
        {
            return "请假示例流程已存在（编码 demo_leave，保留现有定义）";
        }

        var definition = active ?? definitions.FirstOrDefault(d => d.Id == DemoDefinitionId);
        var definitionCreated = definition is null;
        var definitionRevived = false;
        if (definition is null)
        {
            definition = new FlowDefinition
            {
                Id = DemoDefinitionId,
                FlowCode = DemoFlowCode,
                FlowName = "请假流程",
                ModelValue = WorkflowConstants.DesignerModelMimic,
                Category = LeaveCategoryId,
                Version = WorkflowConstants.InitialVersion,
                IsPublish = WorkflowPublishStatus.Published,
                ActivityStatus = WorkflowActivityStatus.Active,
                DelFlag = "0",
                CreateDept = createDept,
                CreateBy = createBy,
                CreateTime = now
            };
            await seed.InsertAsync([definition], cancellationToken);
        }
        else if (definition.DelFlag != "0")
        {
            await seed.UpdateAsync<FlowDefinition>(
                d => d.Id == definition.Id,
                u => u.Set(d => d.DelFlag, "0").Set(d => d.UpdateTime, now),
                includeDeleted: true, ct: cancellationToken);
            definitionRevived = true;
        }

        var nodes = BuildDemoNodes(definition.Id, now, createBy, createDept);
        var nodeIds = nodes.Select(n => n.Id).ToArray();
        var existingNodes = await seed.QueryAsync<FlowNode>(
            n => nodeIds.Contains(n.Id), includeDeleted: true, ct: cancellationToken);
        var existingNodeIds = existingNodes.Select(n => n.Id).ToHashSet();
        var revivedNodeIds = existingNodes.Where(n => n.DelFlag != "0").Select(n => n.Id).ToArray();
        if (revivedNodeIds.Length > 0)
        {
            await seed.UpdateAsync<FlowNode>(
                n => revivedNodeIds.Contains(n.Id),
                u => u.Set(n => n.DelFlag, "0").Set(n => n.UpdateTime, now),
                includeDeleted: true, ct: cancellationToken);
        }

        var newNodes = nodes.Where(n => !existingNodeIds.Contains(n.Id)).ToList();
        if (newNodes.Count > 0)
        {
            await seed.InsertAsync(newNodes, cancellationToken);
        }

        var skips = BuildDemoSkips(definition.Id, now, createBy, createDept);
        var skipIds = skips.Select(s => s.Id).ToArray();
        var existingSkips = await seed.QueryAsync<FlowSkip>(
            s => skipIds.Contains(s.Id), includeDeleted: true, ct: cancellationToken);
        var existingSkipIds = existingSkips.Select(s => s.Id).ToHashSet();
        var revivedSkipIds = existingSkips.Where(s => s.DelFlag != "0").Select(s => s.Id).ToArray();
        if (revivedSkipIds.Length > 0)
        {
            await seed.UpdateAsync<FlowSkip>(
                s => revivedSkipIds.Contains(s.Id),
                u => u.Set(s => s.DelFlag, "0").Set(s => s.UpdateTime, now),
                includeDeleted: true, ct: cancellationToken);
        }

        var newSkips = skips.Where(s => !existingSkipIds.Contains(s.Id)).ToList();
        if (newSkips.Count > 0)
        {
            await seed.InsertAsync(newSkips, cancellationToken);
        }

        var hasStartScope = await seed.AnyAsync<ResourceGrant>(
            scope => scope.ResourceType == WorkflowResourceAccess.DefinitionType
                     && scope.ResourceId == definition.Id,
            cancellationToken);
        if (!hasStartScope)
        {
            await seed.InsertAsync([
                new ResourceGrant
                {
                    ResourceType = WorkflowResourceAccess.DefinitionType,
                    ResourceId = definition.Id,
                    SubjectType = ResourceGrantSubjects.Everyone,
                    SubjectId = 0,
                    Actions = WorkflowResourceAccess.StartBit,
                    CreateDept = createDept,
                    CreateBy = createBy,
                    CreateTime = now
                }
            ], cancellationToken);
        }

        if (definitionCreated)
        {
            return "请假示例流程已创建";
        }

        var touchedNodes = newNodes.Count + revivedNodeIds.Length;
        var touchedSkips = newSkips.Count + revivedSkipIds.Length;
        return definitionRevived || touchedNodes > 0 || touchedSkips > 0
            ? $"请假示例流程已就绪（恢复/补齐 {touchedNodes} 个节点、{touchedSkips} 条跳转）"
            : "请假示例流程已存在";
    }

    private static List<FlowNode> BuildDemoNodes(long definitionId, DateTime now, long createBy, long createDept) =>
    [
        Node(900011L, WorkflowNodeType.Start, definitionId, "start", "开始", "150,200|150,200|0,0|0,0", "0", now, createBy, createDept,
            nodeRatio: "0"),
        // 业务页面真实路由（业务端隐藏静态路由），前端 register.ts 的 flowComponentsMap 用同一字符串作 key；
        // 定义级默认绑定落在申请人节点（开始节点的 PASS 后继）
        Node(900012L, WorkflowNodeType.Between, definitionId, "apply", "请假申请", "300,200|300,200|0,0|0,0", "0", now, createBy, createDept,
            permissionFlag: "${" + WorkflowConstants.Initiator + "}", nodeRatio: "0", formPath: "/workflow/leave/start",
            ext: WorkflowDemoFormDescriptor.ApplyFormExt),
        Node(900013L, WorkflowNodeType.Between, definitionId, "manager", "部门主管审批", "450,200|450,200|0,0|0,0", "0", now, createBy, createDept,
            permissionFlag: $"role:{SystemConstants.SuperAdminRoleId}", nodeRatio: "100", ext: ManagerExt),
        Node(900014L, WorkflowNodeType.End, definitionId, "end", "结束", "600,200|600,200|0,0|0,0", "0", now, createBy, createDept,
            nodeRatio: "0")
    ];

    private static List<FlowSkip> BuildDemoSkips(long definitionId, DateTime now, long createBy, long createDept) =>
    [
        Skip(900021L, definitionId, "start", WorkflowNodeType.Start, "apply", WorkflowNodeType.Between,
            WorkflowSkipType.Pass, "开始→申请人", "220,200|220,200|0,0|0,0", now, createBy, createDept),
        Skip(900022L, definitionId, "apply", WorkflowNodeType.Between, "manager", WorkflowNodeType.Between,
            WorkflowSkipType.Pass, "提交审批", "370,200|370,200|0,0|0,0", now, createBy, createDept),
        Skip(900023L, definitionId, "manager", WorkflowNodeType.Between, "apply", WorkflowNodeType.Between,
            WorkflowSkipType.Reject, "驳回申请人", "450,260|450,260|0,0|0,0", now, createBy, createDept),
        Skip(900024L, definitionId, "manager", WorkflowNodeType.Between, "end", WorkflowNodeType.End,
            WorkflowSkipType.Pass, "审批通过", "520,200|520,200|0,0|0,0", now, createBy, createDept)
    ];

    private static FlowNode Node(long id, int nodeType, long definitionId, string code, string name,
        string coordinate, string delFlag, DateTime now, long createBy, long createDept,
        string? permissionFlag = null, string? nodeRatio = null, string? formPath = null, string? ext = null) => new()
        {
            Id = id,
            NodeType = nodeType,
            DefinitionId = definitionId,
            NodeCode = code,
            NodeName = name,
            PermissionFlag = permissionFlag,
            NodeRatio = nodeRatio,
            Coordinate = coordinate,
            FormBinding = formPath is null
            ? null
            : WorkflowFormBinding.Business(formPath).ToStorageJson(),
            Ext = ext,
            DelFlag = delFlag,
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        };

    private static FlowSkip Skip(long id, long definitionId, string nowCode, int nowType, string nextCode, int nextType,
        string skipType, string skipName, string coordinate, DateTime now, long createBy, long createDept) => new()
        {
            Id = id,
            DefinitionId = definitionId,
            NowNodeCode = nowCode,
            NowNodeType = nowType,
            NextNodeCode = nextCode,
            NextNodeType = nextType,
            SkipType = skipType,
            SkipName = skipName,
            Coordinate = coordinate,
            DelFlag = "0",
            CreateDept = createDept,
            CreateBy = createBy,
            CreateTime = now
        };
}
