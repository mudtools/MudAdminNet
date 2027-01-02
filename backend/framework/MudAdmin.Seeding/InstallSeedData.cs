using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Seeding;

public sealed record DeptSeed(long Id, long ParentId, string Ancestors, string Name, int Order, bool Demo = false);

public sealed record PostSeed(long Id, long DeptId, string PostCode, string PostName, int Sort, string? Remark = null, bool Demo = false);

public sealed record RoleSeed(long Id, string Name, string Key, int Sort, string DataScope, string? Remark = null);

/// <summary>客户端种子（三端独立 clientId，domain 决定入口与菜单域）。</summary>
public sealed record ClientSeed(
    long Id,
    string ClientKey,
    string ClientId,
    string Domain,
    string DeviceType,
    string AccessPath,
    string GrantType,
    int ActiveTimeout,
    int Timeout,
    string? MinClientVersion = null);

/// <param name="Password">初始密码；为空表示创建时加密随机生成（仅共享演示账号使用，生成结果经导入消息返回一次）。</param>
public sealed record DemoUserSeed(long Id, long DeptId, string UserName, string NickName, long RoleId, string? Password = null);

/// <summary>安装向导核心种子定义的单一数据源；模块专属数据由各模块 <see cref="IInstallSeedContributor"/> 声明。</summary>
internal static class InstallSeedData
{
    /// <summary>数据版本（写入报告与 sys_config）。</summary>
    public const string SeedVersion = InstallSeedMetadata.SeedVersion;

    /// <summary>安装完成标记参数键（用于识别数据库已完成安装）。</summary>
    public const string InstallTimeKey = "sys.install.time";

    public const string InstallVersionKey = "sys.install.version";

    /// <summary>演示数据标记参数键（true=已写入演示数据；运行期缺补同步不读它、也不补演示数据）。</summary>
    public const string DemoDataKey = "sys.install.demoData";

    public const long DemoDataConfigId = 1761700000000000009L;

    /// <summary>演示数据：示例请假流程所需单据规则的主键（演示数据专用段 1761900000000000000 起）。</summary>
    public const long DemoLeaveBillRuleId = 1761900000000000001L;

    /// <summary>演示数据：示例请假单据规则的计数器主键（与规则同属演示段）。</summary>
    public const long DemoLeaveBillRuleSequenceId = 1761900000000000002L;

    /// <summary>演示账号统一初始密码（test/test1）。</summary>
    public const string DemoUserPassword = "666666";

    // 公网演示站点：共享账号 + 白名单最小权限角色（ID 落演示数据段）

    /// <summary>演示组织树中的示例部门 ID（仅作演示组织的一个节点；共享账号所属见 <see cref="AdminDeptId"/>）。</summary>
    public const long DemoDeptId = 1761000000000000110L;

    /// <summary>演示管理员角色 ID（公网演示站点共享账号专属）。</summary>
    public const long DemoViewerRoleId = 1761900000000000005L;

    /// <summary>公网演示站点共享账号用户名。</summary>
    public const string DemoAccountUserName = "demo";

    /// <summary>共享账号随机初始密码长度（去混淆字符集）。</summary>
    public const int DemoAccountPasswordLength = 16;

    // 部门

    public const long RootDeptId = 1761000000000000100L;
    public const long AdminDeptId = 1761000000000000103L;
    public const long DeptScopeUserDeptId = 1761000000000000108L;
    public const long SelfScopeUserDeptId = 1761000000000000102L;

    public static IReadOnlyList<DeptSeed> Depts =>
    [
        new(RootDeptId, 0, "0", "XXX科技", 0),
        new(1761000000000000101L, RootDeptId, "0,1761000000000000100", "深圳总公司", 1),
        new(1761000000000000102L, RootDeptId, "0,1761000000000000100", "长沙分公司", 2, Demo: true),
        new(AdminDeptId, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "研发部门", 1),
        new(1761000000000000104L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "市场部门", 2, Demo: true),
        new(1761000000000000105L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "测试部门", 3, Demo: true),
        new(1761000000000000106L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "财务部门", 4, Demo: true),
        new(1761000000000000107L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "运维部门", 5, Demo: true),
        new(DeptScopeUserDeptId, 1761000000000000102L, "0,1761000000000000100,1761000000000000102", "市场部门", 1, Demo: true),
        new(1761000000000000109L, 1761000000000000102L, "0,1761000000000000100,1761000000000000102", "财务部门", 2, Demo: true),
        new(DemoDeptId, RootDeptId, "0,1761000000000000100", "演示部门", 3, Demo: true)
    ];

    // 岗位

    public const long DefaultPostId = 1761200000000000001L;

    /// <summary>岗位（管理员默认关联董事长岗位；其余为演示数据）。</summary>
    public static IReadOnlyList<PostSeed> Posts =>
    [
        new(DefaultPostId, AdminDeptId, "ceo", "董事长", 1),
        new(1761200000000000002L, RootDeptId, "se", "项目经理", 2, Demo: true),
        new(1761200000000000003L, RootDeptId, "hr", "人力资源", 3, Demo: true),
        new(1761200000000000004L, RootDeptId, "user", "普通员工", 4, Demo: true)
    ];

    // 角色（超级管理员由安装步骤单独创建）

    public const long DeptScopeRoleId = 1761300000000000003L;
    public const long SelfScopeRoleId = 1761300000000000004L;

    public static IReadOnlyList<RoleSeed> ExtraRoles =>
    [
        new(DeptScopeRoleId, "本部门及以下", "test1", 3, "4", "演示角色：本部门及以下数据权限"),
        new(SelfScopeRoleId, "仅本人", "test2", 4, "5", "演示角色：仅本人数据权限"),
        // 数据范围「本部门及以下」：共享账号挂在演示数据归属部门（研发部门），DataScope=4 即覆盖演示业务数据，无需 sys_role_dept 授权行
        new(DemoViewerRoleId, "演示管理员", "demo_viewer", 5, "4", "公网演示站点共享账号：白名单最小权限")
    ];

    /// <summary>
    /// 公网演示站点共享账号的白名单权限码（唯一授权来源）：只有此列中的菜单会被授权，
    /// 未列出的一律不可见、不可调用。新增展示能力必须显式加入本列，禁止默认开放。
    /// 本列只收录<b>管理端会话可装配</b>的权限码（Domain=admin 的菜单/按钮）：共享账号按拍板只用管理端登录，
    /// LoginUserBuilder 会按客户端域过滤权限，跨域授权对会话不可见、前端也无对应页面，等于“授权空气”。
    /// 业务域作业入口（我的待办/我发起的/发起流程/请假）不纳入，如需演示须另立管理端入口后追加。
    /// </summary>
    public static IReadOnlyList<string> DemoViewerMenuPerms =>
    [
        // AI 对话（必放）
        "ai:chat:use", "ai:agent:query",
        "ai:knowledge:list", "ai:knowledge:query", "ai:knowledge:read",
        "ai:knowledge:document:list", "ai:knowledge:reference:list",
        // 工作流（管理域只读：流程定义 / 表单中心 / 流程实例查询）
        "workflow:instance:list", "workflow:instance:query",
        "workflow:definition:list", "workflow:definition:query",
        "workflow:form:list", "workflow:form:query", "workflow:form:data:list", "workflow:form:data:query",
        // 文档中心（只读）
        "document:list", "document:document:preview", "document:document:download",
        "document:category:list", "document:tag:list", "document:report:view"
    ];

    // 演示用户（test/test1 + 公网演示共享账号 demo）

    public static IReadOnlyList<DemoUserSeed> DemoUsers =>
    [
        new(1761100000000000003L, DeptScopeUserDeptId, "test", "本部门及以下 密码666666", DeptScopeRoleId, DemoUserPassword),
        new(1761100000000000004L, SelfScopeUserDeptId, "test1", "仅本人 密码666666", SelfScopeRoleId, DemoUserPassword),
        // 共享账号挂在演示数据归属部门（研发部门 AdminDeptId），配合 DataScope=4 才能看到示例流程/文档；不注入固定密码，创建时随机生成并经导入消息返回一次
        new(SystemConstants.DemoAccountUserId, AdminDeptId, DemoAccountUserName, "演示管理员", DemoViewerRoleId)
    ];

    // 菜单主键（固定值保证重复安装幂等）

    public const long SystemDirId = 1761400000000000001L;
    public const long MonitorDirId = 1761400000000000002L;
    public const long ToolDirId = 1761400000000000003L;

    private const long LogDir = 1761400000000000108L;
    private const long OperLogMenu = 1761400000000000500L;
    private const long LoginLogMenu = 1761400000000000501L;
    private const long OnlineMenu = 1761400000000000109L;
    private const long CacheMenu = 1761400000000000113L;
    private const long OssMenu = 1761400000000000118L;
    private const long ClientMenu = 1761400000000000123L;
    private const long OssConfigMenu = 1761400000000000133L;

    /// <summary>文件与存储目录（系统管理下二级目录：文件列表 / 存储配置）</summary>
    private const long FileStorageDir = 1761400000000000145L;

    /// <summary>业务应用目录（system:business-app:*，治理端维护）</summary>
    private const long BusinessAppMenu = 1761400000000000141L;

    /// <summary>AI 配置（一级目录；搭建与接入：模型 / 提示词 / 智能体 / 技能 / 记忆 / 工具授权 / MCP 服务）</summary>
    public const long AiDirId = 1761400000000000005L;

    /// <summary>AI 运营（一级目录；计量、成本、定时执行、观测与质量：用量 / 额度 / 自动任务 / 运行记录 / 回归评测）</summary>
    public const long AiOpsDirId = 1761400000000000150L;

    private const long AiModelMenu = 1761400000000000134L;
    /// <summary>AI 工具授权（独立授权表不与菜单权限混用）</summary>
    private const long AiToolMenu = 1761400000000000137L;
    private const long AiPromptMenu = 1761400000000000138L;
    /// <summary>AI 知识库一级目录（与「AI 配置」「AI 运营」平级；下挂知识库 / 文档与索引 / 召回测试）</summary>
    public const long AiKnowledgeDir = 1761400000000000146L;

    /// <summary>AI 知识库（一级目录下治理入口，ID 沿用 0142 只换父级）</summary>
    private const long AiKnowledgeMenu = 1761400000000000142L;

    /// <summary>AI 知识库 · 文档与索引（跨库队列，运维台）</summary>
    private const long AiKnowledgeDocumentsMenu = 1761400000000000147L;

    /// <summary>AI 知识库 · 召回测试（多库调试台）</summary>
    private const long AiKnowledgeRetrievalMenu = 1761400000000000148L;
    /// <summary>MCP 服务（数据库维护连接与加密请求头）</summary>
    private const long AiMcpMenu = 1761400000000000143L;
    private const long AiAgentMenu = 1761400000000000139L;
    /// <summary>编辑智能体（隐藏路由标签页：agent-edit/index/:agentId，复用编辑权限，不进行侧栏）</summary>
    private const long AiAgentEditMenu = 1761400000000001700L;
    /// <summary>AI 自动任务（任务定义向导；定义仍落 sys_job，执行器固定 aiAgentRun）</summary>
    private const long AiAutoTaskMenu = 1761400000000001659L;
    /// <summary>AI 运行记录（统一观测中心：自动任务 / 对话记录 / 编排图 / 评测 / 知识库索引；取消/删除/重跑/重投为写操作）</summary>
    private const long AiAgentRunMenu = 1761400000000001651L;
    private const long AiUsageMenu = 1761400000000000140L;
    /// <summary>AI 回归评测（评测集 + 回放 diff；读 ai:eval:list，写 ai:eval:manage）</summary>
    private const long AiEvalMenu = 1761400000000001697L;
    /// <summary>AI 额度管理（用户/部门 × 模型的每日双上限配置，按钮占 1695/1696）</summary>
    private const long AiQuotaMenu = 1761400000000001694L;
    /// <summary>AI 记忆（用户长期记忆治理入口）</summary>
    private const long AiMemoryMenu = 1761400000000000144L;
    /// <summary>AI 技能（ZIP 导入的提示词指令包，注册为 skill_{name} 工具）</summary>
    private const long AiSkillMenu = 1761400000000000149L;

    /// <summary>单据规则（系统管理，sort 14）</summary>
    private const long BillRuleMenu = 1761400000000000135L;

    /// <summary>敏感词规则（系统管理，sort 15）</summary>
    private const long SensitiveTermMenu = 1761400000000000136L;
    private const long GenMenu = 1761400000000000115L;
    private const long GenEditMenu = 1761400000000000116L;
    private const long NoticeMenu = 1761400000000000107L;
    /// <summary>调度中心（一级目录；下挂运行概览 / 调度任务 / 执行历史 / 调度实例四个独立页面）</summary>
    public const long SchedulerDirId = 1761400000000018000L;
    private const long SchedulerOverviewMenu = 1761400000000018020L;
    private const long SchedulerJobsMenu = 1761400000000018021L;
    private const long SchedulerLogsMenu = 1761400000000018022L;
    private const long SchedulerInstancesMenu = 1761400000000018023L;
    private const long ModuleSeedMenu = 1761400000000019010L;

    /// <summary>AI 对话（管理域一级菜单；权限码 ai:chat:use，页面在 Ai:Enabled=false 时展示引导态）</summary>
    private const long AssistantMenu = 1761400000000000004L;

    /// <summary>AI 对话（业务域一级菜单；与治理侧菜单共用权限码与页面组件）</summary>
    private const long BizAssistantMenu = 1761400000000000006L;

    /// <summary>AI 知识库（业务域只读入口；管理端治理入口仍为 AiKnowledgeMenu）</summary>
    private const long BizKnowledgeMenu = 1761400000000000007L;

    public static IReadOnlyList<MenuSeed> Menus
    {
        get
        {
            var list = new List<MenuSeed>
            {
                // 一级菜单
                // 一级排序：总览（静态置顶）→ 业务协同/AI 治理前置 → 平台治理靠后 → 关于沉底
                new(SystemDirId, 0, "系统管理", 70, "M", "system", null, null, "eos-icons:system-group", I18nKey: "menu.system.root", Group: "platform"),
                new(MonitorDirId, 0, "系统监控", 90, "M", "monitor", null, null, "solar:monitor-camera-outline", I18nKey: "menu.monitor.root", Group: "platform"),
                // 调度中心为一级目录（sort=80）：四个独立子页，不再用页内 Tab 承载独立功能
                new(SchedulerDirId, 0, "调度中心", 80, "M", "scheduler", null, null, "lucide:clock", I18nKey: "menu.scheduler.root", Group: "platform"),
                new(ToolDirId, 0, "系统工具", 100, "M", "tool", null, null, "ant-design:tool-outlined", I18nKey: "menu.tool.root", Group: "platform"),
                new(AssistantMenu, 0, "AI 对话", 10, "C", "assistant", "ai/assistant/index", "ai:chat:use", "lucide:bot", I18nKey: "menu.ai.assistant", Group: "business"),
                new(AiDirId, 0, "AI 配置", 50, "M", "ai", null, null, "lucide:sparkles", I18nKey: "menu.ai.root", Group: "ai"),
                new(AiOpsDirId, 0, "AI 运营", 60, "M", "ai-ops", null, null, "lucide:activity", I18nKey: "menu.ai.ops.root", Group: "ai"),
                // AI 知识库为一级目录（sort=40，位于 AI 治理分组）
                new(AiKnowledgeDir, 0, "AI 知识库", 40, "M", "ai-knowledge", null, null, "lucide:book-open-text", I18nKey: "menu.aiKnowledge.root", Group: "ai"),
                // 业务端入口：同一能力、同一权限码，挂在业务域（域由 token 的 clientid 决定，管理端不显示）
                // Mobile=true：APP 首页宫格由 getRouters(deviceType=app) 驱动，映射见 app/src/workspace/entries.ts
                new(BizAssistantMenu, 0, "AI 对话", 6, "C", "ai", "ai/dialog/index", "ai:chat:use", "lucide:bot",
                    Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.ai.assistant"),
                new(BizKnowledgeMenu, 0, "AI 知识库", 7, "C", "ai-knowledge",
                    "ai/knowledge/index", "ai:knowledge:apply", "lucide:book-open-text",
                    Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.ai.knowledge"),

                // AI 配置（搭建与接入：使用者入口「AI 对话」保持独立一级菜单）
                // 菜单 C 型 perms 规则：必须等于该页 list 端点实际使用的权限码，否则「授了菜单却调不动接口」
                new(AiModelMenu, AiDirId, "AI 模型", 1, "C", "model", "ai/model/index", "ai:model:list", "lucide:bot-message-square", I18nKey: "menu.ai.model"),
                new(AiPromptMenu, AiDirId, "提示词资产", 2, "C", "prompt", "ai/prompt/index", "ai:prompt:query", "lucide:notebook-pen", I18nKey: "menu.ai.prompt"),
                new(AiAgentMenu, AiDirId, "AI 智能体", 3, "C", "agent", "ai/agent/index", "ai:agent:query", "lucide:brain-circuit", I18nKey: "menu.ai.agent"),
                new(AiAgentEditMenu, AiDirId, "编辑智能体", 20, "C", "agent-edit/index/:agentId", "ai/agent/edit", "ai:agent:edit", "lucide:brain-circuit", Hidden: true, I18nKey: "menu.ai.agentEdit"),
                new(AiSkillMenu, AiDirId, "AI 技能", 4, "C", "skill", "ai/skill/index", "ai:skill:list", "lucide:package-open", I18nKey: "menu.ai.skill"),
                new(AiMemoryMenu, AiDirId, "AI 记忆", 5, "C", "memory", "ai/memory/index", "ai:memory:query", "lucide:brain", I18nKey: "menu.ai.memory"),
                new(AiToolMenu, AiDirId, "工具授权", 6, "C", "tool", "ai/tool/index", "ai:tool:list", "lucide:wrench", I18nKey: "menu.ai.tool"),
                new(AiMcpMenu, AiDirId, "MCP 服务", 7, "C", "mcp-server", "ai/mcp-server/index", "ai:mcp:query", "lucide:plug", I18nKey: "menu.ai.mcp"),

                // AI 运营（计量、成本、定时执行、观测与质量）
                new(AiUsageMenu, AiOpsDirId, "用量分析", 1, "C", "usage", "ai/usage/index", "ai:usage:list", "lucide:chart-column", I18nKey: "menu.ai.usage"),
                new(AiQuotaMenu, AiOpsDirId, "额度管理", 2, "C", "quota", "ai/quota/index", "ai:quota:list", "lucide:gauge", I18nKey: "menu.ai.quota"),
                new(AiAutoTaskMenu, AiOpsDirId, "AI 自动任务", 3, "C", "auto-task", "ai/auto-task/index", "ai:auto-task:list", "lucide:calendar-clock", I18nKey: "menu.ai.autoTask"),
                new(AiAgentRunMenu, AiOpsDirId, "运行记录", 4, "C", "run-records", "ai/run-records/index", "ai:agent-run:list", "lucide:list-todo", I18nKey: "menu.ai.agentRun"),
                new(AiEvalMenu, AiOpsDirId, "回归评测", 5, "C", "eval", "ai/eval/index", "ai:eval:list", "lucide:flask-conical", I18nKey: "menu.ai.eval"),

                // AI 知识库（一级目录子页）：知识库治理 + 跨库文档队列 + 多库召回测试
                new(AiKnowledgeMenu, AiKnowledgeDir, "知识库", 1, "C", "library", "ai-knowledge/library/index", "ai:knowledge:list", "lucide:library", I18nKey: "menu.aiKnowledge.library"),
                new(AiKnowledgeDocumentsMenu, AiKnowledgeDir, "文档与索引", 2, "C", "documents", "ai-knowledge/documents/index", "ai:knowledge:document:list", "lucide:files", I18nKey: "menu.aiKnowledge.documents"),
                new(AiKnowledgeRetrievalMenu, AiKnowledgeDir, "召回测试", 3, "C", "retrieval", "ai-knowledge/retrieval/index", "ai:knowledge:query", "lucide:scan-search", I18nKey: "menu.aiKnowledge.retrieval"),

                // 系统管理
                new(1761400000000000100L, SystemDirId, "用户管理", 1, "C", "user", "system/user/index", "system:user:list", "ant-design:user-outlined", I18nKey: "menu.system.user"),
                new(1761400000000000101L, SystemDirId, "角色管理", 2, "C", "role", "system/role/index", "system:role:list", "eos-icons:role-binding-outlined", I18nKey: "menu.system.role"),
                new(1761400000000000102L, SystemDirId, "菜单管理", 3, "C", "menu", "system/menu/index", "system:menu:list", "ic:sharp-menu", I18nKey: "menu.system.menu"),
                new(1761400000000000103L, SystemDirId, "部门管理", 4, "C", "dept", "system/dept/index", "system:dept:list", "mingcute:department-line", I18nKey: "menu.system.dept"),
                new(1761400000000000104L, SystemDirId, "岗位管理", 5, "C", "post", "system/post/index", "system:post:list", "icon-park-outline:appointment", I18nKey: "menu.system.post"),
                new(1761400000000000105L, SystemDirId, "字典管理", 6, "C", "dict", "system/dict/index", "system:dict:list", "fluent-mdl2:dictionary", I18nKey: "menu.system.dict"),
                new(1761400000000000106L, SystemDirId, "参数设置", 7, "C", "config", "system/config/index", "system:config:list", "ant-design:setting-outlined", I18nKey: "menu.system.config"),
                new(NoticeMenu, SystemDirId, "通知公告", 8, "C", "notice", "system/notice/index", "system:notice:list", "fe:notice-push", I18nKey: "menu.system.notice"),
                new(LogDir, SystemDirId, "日志管理", 9, "M", "log", null, null, "material-symbols:logo-dev-outline", I18nKey: "menu.system.log.root"),
                new(FileStorageDir, SystemDirId, "文件与存储", 10, "M", "oss", null, null, "solar:folder-with-files-outline", I18nKey: "menu.system.fileStorage"),
                new(OssMenu, FileStorageDir, "文件列表", 1, "C", "list", "system/oss/index", "system:oss:list", "solar:folder-with-files-outline", I18nKey: "menu.system.oss"),
                new(OssConfigMenu, FileStorageDir, "存储配置", 2, "C", "config", "system/oss-config/index", "system:ossConfig:list", "ant-design:setting-outlined", I18nKey: "menu.system.ossConfig"),
                new(ClientMenu, SystemDirId, "客户端管理", 11, "C", "client", "system/client/index", "system:client:list", "solar:monitor-smartphone-outline", I18nKey: "menu.system.client"),
                new(BillRuleMenu, SystemDirId, "单据规则", 13, "C", "bill-rule", "system/bill-rule/index", "system:billRule:list", "lucide:hash", I18nKey: "menu.system.billRule"),
                new(SensitiveTermMenu, SystemDirId, "敏感词规则", 14, "C", "sensitive-term", "system/sensitive-term/index", "system:sensitiveTerm:list", "lucide:eye-off", I18nKey: "menu.system.sensitiveTerm"),
                new(BusinessAppMenu, SystemDirId, "业务应用", 15, "C", "business-app", "system/business-app/index", "system:business-app:list", "material-symbols:apps", I18nKey: "menu.system.businessApp"),
                new(1761400000000000130L, SystemDirId, "分配用户", 2, "C", "role-auth/user/:roleId", "system/role/authUser", "system:role:edit", "eos-icons:role-binding-outlined", Hidden: true, I18nKey: "menu.system.roleAssignUser"),
                new(1761400000000000131L, SystemDirId, "分配角色", 1, "C", "user-auth/role/:userId", "system/user/authRole", "system:user:edit", "#", Hidden: true, I18nKey: "menu.system.userAssignRole"),

                // 系统监控
                new(OnlineMenu, MonitorDirId, "在线用户", 1, "C", "online", "monitor/online/index", "monitor:online:list", "material-symbols:generating-tokens-outline", I18nKey: "menu.monitor.online"),
                new(CacheMenu, MonitorDirId, "缓存监控", 5, "C", "cache", "monitor/cache/index", "monitor:cache:list", "devicon:redis-wordmark", I18nKey: "menu.monitor.cache"),
                // 服务监控为 .NET 原生页，不用 Java 时代的 Spring Boot Admin 标识
                new(1761400000000000117L, MonitorDirId, "服务监控", 4, "C", "server", "monitor/server/index", "monitor:admin:list", "icon-park-outline:monitor", I18nKey: "menu.monitor.admin"),

                // 调度中心（一级目录子页）：概览 / 任务定义 / 执行历史 / 实例注册表各自独立成页
                new(SchedulerOverviewMenu, SchedulerDirId, "运行概览", 1, "C", "overview", "monitor/scheduler/overview/index", "monitor:job:list", "lucide:layout-dashboard", I18nKey: "menu.scheduler.overview"),
                new(SchedulerJobsMenu, SchedulerDirId, "调度任务", 2, "C", "jobs", "monitor/scheduler/jobs/index", "monitor:job:list", "lucide:list-checks", I18nKey: "menu.scheduler.jobs"),
                new(SchedulerLogsMenu, SchedulerDirId, "执行历史", 3, "C", "logs", "monitor/scheduler/logs/index", "monitor:jobLog:list", "lucide:history", I18nKey: "menu.scheduler.logs"),
                new(SchedulerInstancesMenu, SchedulerDirId, "调度实例", 4, "C", "instances", "monitor/scheduler/instances/index", "monitor:job:list", "lucide:server-cog", I18nKey: "menu.scheduler.instances"),

                // 日志管理
                new(OperLogMenu, LogDir, "操作日志", 1, "C", "operlog", "monitor/operlog/index", "monitor:operlog:list", "arcticons:one-hand-operation", I18nKey: "menu.system.log.operation"),
                new(LoginLogMenu, LogDir, "登录日志", 2, "C", "logininfo", "monitor/logininfo/index", "monitor:logininfo:list", "streamline:interface-login-dial-pad-finger-password-dial-pad-dot-finger", I18nKey: "menu.system.log.login"),

                // 系统工具
                new(GenMenu, ToolDirId, "代码生成", 2, "C", "gen", "tool/gen/index", "tool:gen:list", "tabler:code", I18nKey: "menu.tool.gen"),
                new(GenEditMenu, ToolDirId, "修改生成配置", 2, "C", "gen-edit/index/:tableId", "tool/gen/editTable", "tool:gen:edit", "tabler:code", Hidden: true, I18nKey: "menu.tool.genEdit"),
                new(ModuleSeedMenu, ToolDirId, "模块数据", 3, "C", "module-seed", "system/module-seed/index", "system:moduleSeed:list", "lucide:database", I18nKey: "menu.tool.moduleSeed")
            };

            list.AddRange(BuildButtons());
            return list;
        }
    }


    private static IEnumerable<MenuSeed> BuildButtons()
    {
        static MenuSeed Btn(long id, long parentId, string name, string perms, int order) =>
            new(id, parentId, name, order, "F", string.Empty, null, perms, "#");

        return
        [
            // 用户管理
            Btn(1761400000000001001L, 1761400000000000100L, "用户查询", "system:user:query", 1),
            Btn(1761400000000001002L, 1761400000000000100L, "用户新增", "system:user:add", 2),
            Btn(1761400000000001003L, 1761400000000000100L, "用户修改", "system:user:edit", 3),
            Btn(1761400000000001004L, 1761400000000000100L, "用户删除", "system:user:remove", 4),
            Btn(1761400000000001005L, 1761400000000000100L, "用户导出", "system:user:export", 5),
            Btn(1761400000000001006L, 1761400000000000100L, "用户导入", "system:user:import", 6),
            Btn(1761400000000001007L, 1761400000000000100L, "重置密码", "system:user:resetPwd", 7),
            // 角色管理
            Btn(1761400000000001008L, 1761400000000000101L, "角色查询", "system:role:query", 1),
            Btn(1761400000000001009L, 1761400000000000101L, "角色新增", "system:role:add", 2),
            Btn(1761400000000001010L, 1761400000000000101L, "角色修改", "system:role:edit", 3),
            Btn(1761400000000001011L, 1761400000000000101L, "角色删除", "system:role:remove", 4),
            Btn(1761400000000001012L, 1761400000000000101L, "角色导出", "system:role:export", 5),
            // 菜单管理
            Btn(1761400000000001013L, 1761400000000000102L, "菜单查询", "system:menu:query", 1),
            Btn(1761400000000001014L, 1761400000000000102L, "菜单新增", "system:menu:add", 2),
            Btn(1761400000000001015L, 1761400000000000102L, "菜单修改", "system:menu:edit", 3),
            Btn(1761400000000001016L, 1761400000000000102L, "菜单删除", "system:menu:remove", 4),
            // 部门管理
            Btn(1761400000000001017L, 1761400000000000103L, "部门查询", "system:dept:query", 1),
            Btn(1761400000000001018L, 1761400000000000103L, "部门新增", "system:dept:add", 2),
            Btn(1761400000000001019L, 1761400000000000103L, "部门修改", "system:dept:edit", 3),
            Btn(1761400000000001020L, 1761400000000000103L, "部门删除", "system:dept:remove", 4),
            // 岗位管理
            Btn(1761400000000001021L, 1761400000000000104L, "岗位查询", "system:post:query", 1),
            Btn(1761400000000001022L, 1761400000000000104L, "岗位新增", "system:post:add", 2),
            Btn(1761400000000001023L, 1761400000000000104L, "岗位修改", "system:post:edit", 3),
            Btn(1761400000000001024L, 1761400000000000104L, "岗位删除", "system:post:remove", 4),
            Btn(1761400000000001025L, 1761400000000000104L, "岗位导出", "system:post:export", 5),
            // 字典管理
            Btn(1761400000000001026L, 1761400000000000105L, "字典查询", "system:dict:query", 1),
            Btn(1761400000000001027L, 1761400000000000105L, "字典新增", "system:dict:add", 2),
            Btn(1761400000000001028L, 1761400000000000105L, "字典修改", "system:dict:edit", 3),
            Btn(1761400000000001029L, 1761400000000000105L, "字典删除", "system:dict:remove", 4),
            Btn(1761400000000001030L, 1761400000000000105L, "字典导出", "system:dict:export", 5),
            // 参数设置
            Btn(1761400000000001031L, 1761400000000000106L, "参数查询", "system:config:query", 1),
            Btn(1761400000000001032L, 1761400000000000106L, "参数新增", "system:config:add", 2),
            Btn(1761400000000001033L, 1761400000000000106L, "参数修改", "system:config:edit", 3),
            Btn(1761400000000001034L, 1761400000000000106L, "参数删除", "system:config:remove", 4),
            Btn(1761400000000001035L, 1761400000000000106L, "参数导出", "system:config:export", 5),
            // 通知公告
            Btn(1761400000000001036L, NoticeMenu, "公告查询", "system:notice:query", 1),
            Btn(1761400000000001037L, NoticeMenu, "公告新增", "system:notice:add", 2),
            Btn(1761400000000001038L, NoticeMenu, "公告修改", "system:notice:edit", 3),
            Btn(1761400000000001039L, NoticeMenu, "公告删除", "system:notice:remove", 4),
            Btn(1761400000000019000L, NoticeMenu, "公告导出", "system:notice:export", 5),
            // 操作日志（查询权限由菜单的 monitor:operlog:list 覆盖，不再单独建 query 孤儿按钮）
            Btn(1761400000000001041L, OperLogMenu, "操作删除", "monitor:operlog:remove", 2),
            Btn(1761400000000001042L, OperLogMenu, "日志导出", "monitor:operlog:export", 4),
            // 登录日志（同上：list 由菜单覆盖；query 孤儿按钮已删除）
            Btn(1761400000000001044L, LoginLogMenu, "登录删除", "monitor:logininfo:remove", 2),
            Btn(1761400000000001045L, LoginLogMenu, "日志导出", "monitor:logininfo:export", 3),
            Btn(1761400000000001050L, LoginLogMenu, "账户解锁", "monitor:logininfo:unlock", 4),
            // 在线用户（query/batchLogout 无对应端点，已删除）
            Btn(1761400000000001048L, OnlineMenu, "单条强退", "monitor:online:forceLogout", 3),
            // 缓存监控
            Btn(1761400000000019001L, CacheMenu, "缓存清除", "monitor:cache:remove", 1),
            // 模块数据
            Btn(1761400000000019011L, ModuleSeedMenu, "模块数据同步", "system:moduleSeed:sync", 1),
            // 调度任务（任务定义与执行控制）
            Btn(1761400000000018001L, SchedulerJobsMenu, "任务查询", "monitor:job:list", 1),
            Btn(1761400000000018002L, SchedulerJobsMenu, "任务触发", "monitor:job:trigger", 2),
            Btn(1761400000000018003L, SchedulerJobsMenu, "任务暂停", "monitor:job:pause", 3),
            Btn(1761400000000018004L, SchedulerJobsMenu, "任务恢复", "monitor:job:resume", 4),
            // 自定义定时任务（运行期新增，仅作用于 sys_job 定义；暂停/恢复复用上面的任务暂停/恢复权限）
            Btn(1761400000000018005L, SchedulerJobsMenu, "新增任务", "monitor:job:add", 5),
            Btn(1761400000000018006L, SchedulerJobsMenu, "编辑任务", "monitor:job:edit", 6),
            Btn(1761400000000018007L, SchedulerJobsMenu, "删除任务", "monitor:job:remove", 7),
            // 执行历史（权限码保持 monitor:jobLog:*）
            Btn(1761400000000018011L, SchedulerLogsMenu, "日志查询", "monitor:jobLog:list", 1),
            Btn(1761400000000018012L, SchedulerLogsMenu, "日志删除", "monitor:jobLog:remove", 2),
            Btn(1761400000000018013L, SchedulerLogsMenu, "日志导出", "monitor:jobLog:export", 3),
            // 代码生成
            Btn(1761400000000001055L, GenMenu, "生成查询", "tool:gen:query", 1),
            Btn(1761400000000001056L, GenMenu, "生成修改", "tool:gen:edit", 2),
            Btn(1761400000000001057L, GenMenu, "生成删除", "tool:gen:remove", 3),
            Btn(1761400000000001058L, GenMenu, "导入代码", "tool:gen:import", 4),
            Btn(1761400000000001059L, GenMenu, "预览代码", "tool:gen:preview", 5),
            Btn(1761400000000001060L, GenMenu, "生成代码", "tool:gen:code", 6),
            // 文件与存储（文件列表 / 存储配置）
            Btn(1761400000000001600L, OssMenu, "文件查询", "system:oss:query", 1),
            Btn(1761400000000001601L, OssMenu, "文件上传", "system:oss:upload", 2),
            Btn(1761400000000001602L, OssMenu, "文件下载", "system:oss:download", 3),
            Btn(1761400000000001603L, OssMenu, "文件删除", "system:oss:remove", 4),
            Btn(1761400000000001620L, OssConfigMenu, "配置查询", "system:ossConfig:list", 1),
            Btn(1761400000000001621L, OssConfigMenu, "配置添加", "system:ossConfig:add", 2),
            Btn(1761400000000001622L, OssConfigMenu, "配置编辑", "system:ossConfig:edit", 3),
            Btn(1761400000000001623L, OssConfigMenu, "配置删除", "system:ossConfig:remove", 4),
            // AI 模型配置（setDefault/changeStatus/test 复用 ai:model:edit，不额外建孤儿权限点）
            Btn(1761400000000001630L, AiModelMenu, "模型查询", "ai:model:list", 1),
            Btn(1761400000000001631L, AiModelMenu, "模型新增", "ai:model:add", 2),
            Btn(1761400000000001632L, AiModelMenu, "模型修改", "ai:model:edit", 3),
            Btn(1761400000000001633L, AiModelMenu, "模型删除", "ai:model:remove", 4),
            // AI 工具授权（工具清单 + 覆盖式授权；权限码与菜单同源，无孤儿权限点）
            Btn(1761400000000001640L, AiToolMenu, "工具查询", "ai:tool:list", 1),
            Btn(1761400000000001641L, AiToolMenu, "工具授权", "ai:tool:edit", 2),
            // AI 提示词资产（菜单 perms 与 list 端点同码 ai:prompt:query，无孤儿权限点）
            Btn(1761400000000001080L, AiPromptMenu, "提示词查询", "ai:prompt:query", 1),
            Btn(1761400000000001081L, AiPromptMenu, "提示词新增", "ai:prompt:add", 2),
            Btn(1761400000000001082L, AiPromptMenu, "提示词修改", "ai:prompt:edit", 3),
            Btn(1761400000000001083L, AiPromptMenu, "提示词删除", "ai:prompt:remove", 4),
            // AI 智能体（草稿/版本/发布各自独立，不复用 edit）
            Btn(1761400000000001642L, AiAgentMenu, "智能体查询", "ai:agent:query", 1),
            Btn(1761400000000001643L, AiAgentMenu, "智能体新增", "ai:agent:add", 2),
            Btn(1761400000000001644L, AiAgentMenu, "智能体修改", "ai:agent:edit", 3),
            Btn(1761400000000001645L, AiAgentMenu, "智能体删除", "ai:agent:remove", 4),
            Btn(1761400000000001646L, AiAgentMenu, "智能体发布", "ai:agent:publish", 5),
            Btn(1761400000000001647L, AiAgentMenu, "智能体回滚", "ai:agent:rollback", 6),
            Btn(1761400000000001648L, AiAgentMenu, "智能体归档", "ai:agent:archive", 7),
            // 模板库：列表/预览/套用共用 ai:template:list；套用只生成草稿载荷，写入仍走 ai:agent:add 的草稿端点
            Btn(1761400000000001649L, AiAgentMenu, "模板套用", "ai:template:list", 8),
            // AI 额度管理（新增/修改/删除合并为一个编辑权，与工具授权页风格一致）
            Btn(1761400000000001695L, AiQuotaMenu, "额度查询", "ai:quota:list", 1),
            Btn(1761400000000001696L, AiQuotaMenu, "额度配置", "ai:quota:edit", 2),
            // AI 用量分析（只读，独立于 ai:model:*：看用量不含 apiKey 编辑能力）
            Btn(1761400000000001650L, AiUsageMenu, "用量查询", "ai:usage:list", 1),
            // AI 自动任务运行记录（列表/详情只读，取消/删除为写操作）
            Btn(1761400000000001652L, AiAgentRunMenu, "运行查询", "ai:agent-run:list", 1),
            Btn(1761400000000001653L, AiAgentRunMenu, "取消运行", "ai:agent-run:cancel", 2),
            Btn(1761400000000001654L, AiAgentRunMenu, "删除运行", "ai:agent-run:remove", 3),
            Btn(1761400000000001655L, AiAgentRunMenu, "重跑运行", "ai:agent-run:retry", 4),
            Btn(1761400000000001656L, AiAgentRunMenu, "重投结果", "ai:agent-run:redeliver", 5),
            Btn(1761400000000001701L, AiAgentRunMenu, "对话记录查询", "ai:chat-session:list", 6),
            Btn(1761400000000001702L, AiAgentRunMenu, "编排运行查询", "ai:workflow-run:list", 7),
            // AI 自动任务（结构化配置入口；任务定义仍落在 sys_job，授权与运行记录独立）
            Btn(1761400000000001657L, AiAutoTaskMenu, "自动任务查询", "ai:auto-task:list", 1),
            Btn(1761400000000001658L, AiAutoTaskMenu, "自动任务管理", "ai:auto-task:manage", 2),
            // AI 回归评测（查询/建集批跑分开授权：回放与时间线只读，建集与批跑为写）
            Btn(1761400000000001698L, AiEvalMenu, "评测查询", "ai:eval:list", 1),
            Btn(1761400000000001699L, AiEvalMenu, "评测写操作", "ai:eval:manage", 2),
            // AI 知识库
            Btn(1761400000000001661L, AiKnowledgeMenu, "知识库查询", "ai:knowledge:query", 1),
            Btn(1761400000000001672L, AiKnowledgeMenu, "知识库列表", "ai:knowledge:list", 12),
            Btn(1761400000000001662L, AiKnowledgeMenu, "知识库新增", "ai:knowledge:add", 2),
            Btn(1761400000000001663L, AiKnowledgeMenu, "知识库修改", "ai:knowledge:edit", 3),
            Btn(1761400000000001664L, AiKnowledgeMenu, "知识库状态", "ai:knowledge:status", 4),
            Btn(1761400000000001665L, AiKnowledgeMenu, "知识库删除", "ai:knowledge:remove", 5),
            Btn(1761400000000001666L, AiKnowledgeMenu, "知识文档查询", "ai:knowledge:document:list", 6),
            Btn(1761400000000001667L, AiKnowledgeMenu, "知识文档上传", "ai:knowledge:document:upload", 7),
            Btn(1761400000000001668L, AiKnowledgeMenu, "知识文档重建", "ai:knowledge:document:reprocess", 8),
            Btn(1761400000000001669L, AiKnowledgeMenu, "知识文档删除", "ai:knowledge:document:remove", 9),
            Btn(1761400000000001670L, AiKnowledgeMenu, "知识引用查询", "ai:knowledge:reference:list", 10),
            Btn(1761400000000001671L, AiKnowledgeMenu, "知识原文读取", "ai:knowledge:read", 11),
            Btn(1761400000000001673L, AiKnowledgeMenu, "知识库授权", "ai:knowledge:permission:set", 13),
            // AI 知识库（业务端只读：apply 管入口与目录，read 管原文下载）
            Btn(1761400000000001690L, BizKnowledgeMenu, "知识库浏览", "ai:knowledge:apply", 1),
            Btn(1761400000000001691L, BizKnowledgeMenu, "知识原文下载", "ai:knowledge:read", 2),
            // MCP 服务
            Btn(1761400000000001680L, AiMcpMenu, "MCP 查询", "ai:mcp:query", 1),
            Btn(1761400000000001681L, AiMcpMenu, "MCP 新增", "ai:mcp:add", 2),
            Btn(1761400000000001682L, AiMcpMenu, "MCP 修改", "ai:mcp:edit", 3),
            Btn(1761400000000001683L, AiMcpMenu, "MCP 删除", "ai:mcp:remove", 4),
            Btn(1761400000000001684L, AiMcpMenu, "MCP 探针", "ai:mcp:probe", 5),
            // AI 记忆（个人记忆查看与维护）
            Btn(1761400000000001692L, AiMemoryMenu, "记忆查询", "ai:memory:query", 1),
            Btn(1761400000000001685L, AiSkillMenu, "技能查询", "ai:skill:list", 1),
            Btn(1761400000000001686L, AiSkillMenu, "技能管理", "ai:skill:manage", 2),
            Btn(1761400000000001693L, AiMemoryMenu, "记忆编辑", "ai:memory:edit", 2),
            // 客户端管理
            Btn(1761400000000001061L, ClientMenu, "客户端管理查询", "system:client:query", 1),
            Btn(1761400000000001062L, ClientMenu, "客户端管理新增", "system:client:add", 2),
            Btn(1761400000000001063L, ClientMenu, "客户端管理修改", "system:client:edit", 3),
            Btn(1761400000000001064L, ClientMenu, "客户端管理删除", "system:client:remove", 4),
            Btn(1761400000000001065L, ClientMenu, "客户端管理导出", "system:client:export", 5),
            // 业务应用（列表由菜单权限覆盖；发布与下架同一权限点）
            Btn(1761400000000001075L, BusinessAppMenu, "应用查询", "system:business-app:query", 1),
            Btn(1761400000000001076L, BusinessAppMenu, "应用新增", "system:business-app:add", 2),
            Btn(1761400000000001077L, BusinessAppMenu, "应用修改", "system:business-app:edit", 3),
            Btn(1761400000000001078L, BusinessAppMenu, "应用删除", "system:business-app:remove", 4),
            Btn(1761400000000001079L, BusinessAppMenu, "应用发布/下架", "system:business-app:publish", 5),
            // 单据规则（无导入；重置独立权限点）
            Btn(1761400000000001066L, BillRuleMenu, "单据规则查询", "system:billRule:query", 1),
            Btn(1761400000000001067L, BillRuleMenu, "单据规则新增", "system:billRule:add", 2),
            Btn(1761400000000001068L, BillRuleMenu, "单据规则修改", "system:billRule:edit", 3),
            Btn(1761400000000001069L, BillRuleMenu, "单据规则删除", "system:billRule:remove", 4),
            Btn(1761400000000001070L, BillRuleMenu, "单据规则导出", "system:billRule:export", 5),
            Btn(1761400000000001071L, BillRuleMenu, "重置流水", "system:billRule:reset", 6),
            // 敏感词规则（只停用不删除，无删除/导出权限点）
            Btn(1761400000000001072L, SensitiveTermMenu, "规则查询", "system:sensitiveTerm:query", 1),
            Btn(1761400000000001073L, SensitiveTermMenu, "规则新增", "system:sensitiveTerm:add", 2),
            Btn(1761400000000001074L, SensitiveTermMenu, "规则修改", "system:sensitiveTerm:edit", 3)
        ];
    }

    // 字典

    public static IReadOnlyList<DictTypeSeed> DictTypes =>
    [
        new(1761600000000000001L, "系统开关", "sys_normal_disable"),
        new(1761600000000000003L, "菜单状态", "sys_show_hide"),
        new(1761600000000000004L, "系统是否", "sys_yes_no"),
        new(1761600000000000005L, "通知类型", "sys_notice_type"),
        new(1761600000000000006L, "通知状态", "sys_notice_status"),
        new(1761600000000000007L, "操作类型", "sys_oper_type"),
        new(1761600000000000008L, "系统状态", "sys_common_status"),
        // 用户模块 / 客户端 / 登录日志 / 对象存储页面直接按类型名取值，缺任一项页面选项即空白
        new(1761600000000000009L, "用户性别", "sys_user_gender"),
        new(1761600000000000010L, "设备类型", "sys_device_type"),
        new(1761600000000000011L, "授权类型", "sys_grant_type"),
        new(1761600000000000012L, "权限桶类型", "oss_access_policy"),
        new(1761600000000000013L, "单据规则分类", "bill_rule_category"),
        // AI 平台域：取值与后端常量保持一致（SysAiAgentRun / SysAiAgentVersion /
        // AiChatModes / AiMemoryTypes / SysAiMcpServer），标识与文案变更需同步两端
        new(1761600000000000014L, "AI 自动运行状态", "ai_agent_run_status"),
        new(1761600000000000015L, "AI 自动运行身份模式", "ai_agent_run_identity"),
        new(1761600000000000016L, "AI 自动运行投递状态", "ai_agent_run_delivery"),
        new(1761600000000000017L, "AI 智能体版本状态", "ai_agent_version_status"),
        new(1761600000000000018L, "AI 会话工作模式", "ai_agent_chat_mode"),
        new(1761600000000000019L, "AI 推理档位", "ai_reasoning_effort"),
        new(1761600000000000020L, "AI 思考输出模式", "ai_reasoning_output"),
        new(1761600000000000021L, "AI 配额主体类型", "ai_quota_subject_type"),
        new(1761600000000000022L, "AI 配额冲突策略", "ai_quota_conflict_policy"),
        new(1761600000000000023L, "AI 用量聚合维度", "ai_usage_dimension"),
        new(1761600000000000024L, "AI 记忆类型", "ai_memory_type"),
        new(1761600000000000025L, "AI MCP 传输类型", "ai_mcp_transport_type"),
        new(1761600000000000031L, "AI 编排运行状态", "ai_workflow_run_status"),
        new(1761600000000000032L, "AI 编排运行来源", "ai_workflow_run_source"),
        new(1761600000000000033L, "AI 评测运行状态", "ai_eval_run_status"),
        // 调度中心：取值与 CustomJobTriggerTypes / CustomJobSyncStates / 实例心跳 role 一致
        new(1761600000000000026L, "调度触发类型", "sched_trigger_type"),
        new(1761600000000000027L, "自定义任务同步状态", "sched_job_sync_state"),
        new(1761600000000000028L, "调度实例角色", "sched_instance_role"),
        // 业务应用 / 站内消息：取值与 SysBusinessAppStatuses、PushMessageRules 一致
        new(1761600000000000029L, "业务应用状态", "sys_business_app_status"),
        new(1761600000000000030L, "消息分类", "message_category")
    ];

    public static IReadOnlyList<DictDataSeed> DictData
    {
        get
        {
            var id = 1761601000000000001L;
            var list = new List<DictDataSeed>();

            void Add(string type, params (string Label, string Value, string? ListClass)[] items)
            {
                var sort = 1;
                foreach (var (label, value, listClass) in items)
                {
                    list.Add(new DictDataSeed(id++, type, label, value, sort++, listClass));
                }
            }

            Add("sys_normal_disable", ("正常", "0", "primary"), ("停用", "1", "danger"));
            Add("sys_show_hide", ("显示", "0", "primary"), ("隐藏", "1", "danger"));
            Add("sys_yes_no", ("是", "Y", "primary"), ("否", "N", "danger"));
            Add("sys_notice_type", ("通知", "1", "warning"), ("公告", "2", "success"));
            Add("sys_notice_status", ("正常", "0", "primary"), ("关闭", "1", "danger"));
            Add("sys_oper_type",
                ("其它", "0", "info"), ("新增", "1", "info"), ("修改", "2", "info"), ("删除", "3", "danger"),
                ("授权", "4", "primary"), ("导出", "5", "warning"), ("导入", "6", "warning"), ("强退", "7", "danger"),
                ("生成代码", "8", "warning"), ("清空数据", "9", "danger"));
            Add("sys_common_status", ("成功", "0", "primary"), ("失败", "1", "danger"));

            // 下面几组必须按既有顺序追加，保证已安装库的字典主键不漂移
            Add("sys_user_gender", ("男", "0", null), ("女", "1", null), ("未知", "2", null));
            Add("sys_device_type", ("电脑端", "pc", "primary"), ("移动端", "app", "success"),
                ("小程序", "xcx", "warning"));
            Add("sys_grant_type", ("密码认证", "password", "primary"), ("短信认证", "sms", "success"),
                ("邮件认证", "email", "warning"), ("社交登录", "social", "info"),
                ("小程序登录", "xcx", "info"));
            Add("oss_access_policy", ("公共读", "0", "primary"), ("私有", "1", "warning"),
                ("自定义", "2", "info"));
            // 单据规则分类：业务单据 / 表单 / 系统编码
            Add("bill_rule_category", ("业务单据", "business", "primary"), ("表单", "form", "success"),
                ("系统编码", "system", "info"));

            // AI 平台域：取值与后端常量一致，展示文案集中在字典，页面不再维护第二份标签表。
            // 用显式 ID 追加在连续段之后，避免上面各组的主键顺序漂移。
            var aiDictId = 1761601000000001001L;
            void AddDictGroup(string type, params (string Label, string Value, string? ListClass)[] items)
            {
                var sort = 1;
                foreach (var (label, value, listClass) in items)
                {
                    list.Add(new DictDataSeed(aiDictId++, type, label, value, sort++, listClass));
                }
            }

            AddDictGroup("ai_agent_run_status",
                ("待运行", "Pending", "info"), ("运行中", "Running", "primary"),
                ("成功", "Succeeded", "success"), ("失败", "Failed", "danger"),
                ("已取消", "Cancelled", "default"), ("已中断", "Interrupted", "default"),
                ("需人工处理", "NeedsAttention", "warning"));
            AddDictGroup("ai_agent_run_identity",
                ("创建者", "creator", "primary"), ("系统归因", "system", "default"));
            AddDictGroup("ai_agent_run_delivery",
                ("待投递", "Pending", "info"), ("已投递", "Delivered", "success"),
                ("投递失败", "Failed", "danger"), ("无需投递", "Skipped", "default"));
            AddDictGroup("ai_agent_version_status",
                ("草稿", "Draft", "info"), ("已发布", "Published", "success"),
                ("已归档", "Archived", "default"));
            AddDictGroup("ai_agent_chat_mode",
                ("默认", "default", "primary"), ("规划", "plan", "info"),
                ("询问", "ask", "warning"));
            AddDictGroup("ai_reasoning_effort",
                ("不配置", "none", "default"), ("低", "low", "info"),
                ("中", "medium", "primary"), ("高", "high", "warning"),
                ("超高", "extra_high", "danger"));
            AddDictGroup("ai_reasoning_output",
                ("不输出", "none", "default"), ("摘要", "summary", "primary"),
                ("完整", "full", "success"));
            AddDictGroup("ai_quota_subject_type",
                ("用户", "User", "primary"), ("部门", "Dept", "info"),
                ("角色", "Role", "warning"), ("全局", "Global", "default"));
            AddDictGroup("ai_quota_conflict_policy",
                ("跳过", "skip", "default"), ("覆盖", "overwrite", "warning"));
            AddDictGroup("ai_usage_dimension",
                ("模型", "model", "primary"), ("用户", "user", "info"),
                ("部门", "dept", "warning"));
            AddDictGroup("ai_memory_type",
                ("偏好", "preference", "primary"), ("事实", "fact", "success"),
                ("任务", "task", "warning"), ("其他", "other", "default"));
            AddDictGroup("ai_mcp_transport_type",
                ("自动", "auto", "primary"), ("Streamable HTTP", "streamable_http", "info"),
                ("SSE", "sse", "warning"), ("STDIO", "stdio", "default"));
            AddDictGroup("ai_workflow_run_status",
                ("待运行", "Pending", "info"), ("运行中", "Running", "primary"),
                ("挂起待处理", "WaitingForUser", "warning"), ("成功", "Succeeded", "success"),
                ("失败", "Failed", "danger"), ("需人工处理", "NeedsAttention", "warning"),
                ("已取消", "Cancelled", "default"));
            AddDictGroup("ai_workflow_run_source",
                ("交互对话", "chat", "primary"), ("自动任务", "automation", "info"));
            AddDictGroup("ai_eval_run_status",
                ("待运行", "Pending", "info"), ("运行中", "Running", "primary"),
                ("成功", "Succeeded", "success"), ("失败", "Failed", "danger"));

            // 调度中心：触发类型、自定义任务同步状态、实例角色（取值与后端常量/心跳上报一致）
            var schedDictId = 1761601000000001101L;
            void AddSchedGroup(string type, params (string Label, string Value, string? ListClass)[] items)
            {
                var sort = 1;
                foreach (var (label, value, listClass) in items)
                {
                    list.Add(new DictDataSeed(schedDictId++, type, label, value, sort++, listClass));
                }
            }

            AddSchedGroup("sched_trigger_type",
                ("Cron", "cron", "primary"), ("固定间隔", "interval", "info"),
                ("仅手动", "manual", "default"));
            AddSchedGroup("sched_job_sync_state",
                ("已同步", "synced", "success"), ("待收敛", "pending", "warning"),
                ("执行器未开放", "executorMissing", "danger"));
            AddSchedGroup("sched_instance_role",
                ("管理端（Api）", "api", "primary"), ("执行端（Worker）", "worker", "success"),
                ("AI 执行端（AiWorker）", "ai-worker", "info"), ("未知", "unknown", "default"));

            // 业务应用 / 站内消息（独立基线，避免与连续生成段互相挤占主键）
            var bizDictId = 1761601000000001201L;
            void AddBizGroup(string type, params (string Label, string Value, string? ListClass)[] items)
            {
                var sort = 1;
                foreach (var (label, value, listClass) in items)
                {
                    list.Add(new DictDataSeed(bizDictId++, type, label, value, sort++, listClass));
                }
            }

            AddBizGroup("sys_business_app_status",
                ("草稿", "draft", "default"), ("已发布", "published", "success"),
                ("已下架", "offline", "warning"));
            AddBizGroup("message_category",
                ("通知", "notice", "primary"), ("系统", "system", "default"),
                ("工作流", "workflow", "info"));

            // sys_oper_type 的扩展项（业务类型 10=查询）：不能插在上面的 sys_oper_type 组内——
            // 该组的 ID 由 id++ 连续生成，中间插入会让其后所有字典项主键漂移、已安装库出现重复项。
            // 因此固定在列表末尾用显式 ID 追加，保证既有主键不变、运行期补种可幂等识别。
            list.Add(new DictDataSeed(1761601000000000900L, "sys_oper_type", "查询", "10", 11, "success"));

            return list;
        }
    }

    // 系统参数

    public static IReadOnlyList<ConfigSeed> Configs =>
    [
        // 验证码开关唯一来源是部署配置 Auth:CaptchaEnabled；不再落一条"已废弃"参数行（未发布项目无迁移负担）
        new(1761700000000000002L, "账号自助-是否开启用户注册功能", "sys.account.registerUser", "false",
            Remark: "为 false 时 POST /auth/register 返回「当前系统未开放注册」"),
        new(1761700000000000003L, "OSS 预览列表资源开关", "sys.oss.previewListResource", "true",
            Remark: "为 false 时 /resource/oss/list 仅返回本人上传的资源"),
        new(1761700000000000004L, "安装数据版本", InstallVersionKey, SeedVersion),
        // 用户批量导入的实际读取点（SysUserImport），缺省会静默回退到 123456
        new(1761700000000000006L, "用户管理-账号初始密码", "sys.user.initPassword", "123456",
            Remark: "新增用户/导入用户未填写密码时使用"),
        // 密码错误计数与账号锁定（PasswordAuthStrategy 读取）
        new(1761700000000000007L, "账号自助-密码最大错误次数", "sys.account.maxRetryCount", "5",
            Remark: "连续密码错误达到该次数后锁定账号"),
        new(1761700000000000008L, "账号自助-账号锁定时长", "sys.account.lockTime", "10",
            Remark: "账号锁定时长（分钟），unlock 端点可即时解锁"),
        new(1761700000000000010L, "品牌-应用名称", "sys.brand.name", "MudAdmin.net",
            Remark: "侧边栏/登录页展示的品牌名称，三端共用；前端以构建期默认值兜底"),
        new(1761700000000000011L, "品牌-平台类型", "sys.brand.platform", "",
            Remark: "平台类型副标题；留空时各端使用内置默认（管理端/业务平台端/APP端）")
    ];

    // 客户端（管理端 / 业务端 / APP 三端独立；业务端仅放行作业与个人中心接口）

    public const long AdminClientRowId = 1761800000000000001L;
    public const long BizClientRowId = 1761800000000000002L;
    public const long AppClientRowId = 1761800000000000003L;

    public const string AdminClientId = "mud-admin-2026";
    public const string BizClientId = "mud-biz-2026";
    public const string AppClientId = "mud-app-2026";

    private const string PersonalAccessPath =
        "/auth/**,/system/user/getInfo,/system/user/profile/**,/system/business-app/my,"
        + "/monitor/online,/monitor/online/myself/**,/resource/message,/resource/message/**";

    private const string WorkflowTaskAccessPath =
        "/workflow/task/pageByTaskWait,/workflow/task/pageByTaskFinish,/workflow/task/pageByTaskCopy,"
        + "/workflow/task/mobile/**,/workflow/task/getTask/*,/workflow/task/startContext/*,"
        + "/workflow/task/startWorkFlow,"
        + "/workflow/task/completeTask,/workflow/task/backProcess,/workflow/form/upload,"
        // 协作动作按操作类型逐个放行：移动投影会下发 transfer/addSignature/reductionSignature，
        // 三者缺一都会让端上「按钮能点、请求被客户端路径白名单拦掉」。
        + "/workflow/task/taskOperation/transferTask,/workflow/task/taskOperation/addSignature,"
        + "/workflow/task/taskOperation/reductionSignature,"
        + "/workflow/task/claimTask/*,/workflow/task/ccRead/*,"
        + "/workflow/task/getNextNodeList,/workflow/task/getBackTaskNode/*/*,"
        + "/workflow/form/startable,/workflow/form/startable/*,/workflow/form/start,"
        + "/workflow/form/options,/workflow/form/options/*,"
        + "/workflow/instance/pageByCurrent,/workflow/instance/getInfo/*,"
        + "/workflow/instance/flowHisTaskList/*,"
        + "/workflow/designer/handler-result,/workflow/designer/handler-feedback,"
        + "/workflow/designer/execute/load/*,/workflow/designer/execute/hisLoad/*,"
        + "/workflow/designer/execute/instance/*,/workflow/designer/execute/handle";

    /// <summary>文档中心路径（业务端 / APP 共用）：只做入口放行；可见范围与治理动作由 [RequirePermission] 与文档 ACL 收口。</summary>
    private const string DocumentAccessPath = "/document/**";

    /// <summary>AI 对话使用者路径（业务端 / APP 共用）：不含 /ai/model、/ai/agent、/ai/knowledge 等治理端点，由 [ClientAccess] 拦截。</summary>
    private const string AiChatAccessPath =
        "/ai/config,/ai/chat,/ai/chat/**,/ai/preference,/ai/consent,/ai/session/**,/ai/attachment,"
        + "/ai/quota/my,/ai/tool/action/**,/ai/memory/**";

    /// <summary>知识库消费路径（业务端 / APP 共用）：只读目录与原文下载；增删改、授权与索引运维由 [ClientAccess] 拦截。</summary>
    private const string AiKnowledgeAccessPath =
        "/ai/knowledge/catalog,/ai/knowledge/catalog/**,/ai/knowledge/*/documents/*/content";

    private const string BizAccessPath =
        PersonalAccessPath + ",/system/menu/getRouters,"
        + "/system/message/**,/system/notice/**,/system/dict/**,/system/config/configKey/**,"
        + "/system/social/list,/workflow/designer/user-options," + WorkflowTaskAccessPath
        + ",/workflow/leave,/workflow/leave/**," + DocumentAccessPath
        + "," + AiChatAccessPath + "," + AiKnowledgeAccessPath;

    // APP 也消费 getRouters（deviceType=app 由服务端按 Mobile 标记剪枝）驱动首页入口目录，
    // 并在启动时读品牌参数（sys.brand.*）；文档中心同样有移动端页面（列表/详情/回收站）；
    // 字典数据与版本号供表单/筛选项渲染，只放行读取端点，字典治理端点由 [ClientAccess] 拒绝
    private const string AppAccessPath =
        PersonalAccessPath + ",/system/menu/getRouters,/system/config/configKey/**,"
        + "/system/dict/data/type/**,/system/dict/data/types,/system/dict/data/version,"
        + "/workflow/designer/user-options," + WorkflowTaskAccessPath + "," + DocumentAccessPath
        + "," + AiChatAccessPath + "," + AiKnowledgeAccessPath;

    public static IReadOnlyList<ClientSeed> Clients =>
    [
        // 管理端：治理与设计，唯一可访问全部接口的入口
        new(AdminClientRowId, "admin", AdminClientId, "admin", "pc", "/**",
            "password,sms,email,social", 1800, 28800),
        // 业务端：个人作业与业务应用
        new(BizClientRowId, "biz", BizClientId, "biz", "pc", BizAccessPath,
            "password", 7200, 604800),
        // APP：移动审批，版本协商从 1.0.0 起
        new(AppClientRowId, "app", AppClientId, "biz", "app", AppAccessPath,
            "password,sms,email,social", 7200, 2592000, "1.0.0")
    ];
}

/// <summary>
/// AI 核心资产业种子的单一声明来源：system-default 只是占位符，落库时由 AiAssetSeedService 替换为默认 Chat 模型真实 Key。
/// 提示词分智能体提示词（被发布快照引用）与平台槽位提示词（保存即生效），槽位正文取自 <see cref="AiPromptSlots"/>。
/// </summary>
public static class AiAssetInstallSeeds
{
    private const string SystemAssistantContent =
        "你是系统内置 AI 助手。请使用清晰、简洁的中文回答用户问题；不确定时明确说明，不要编造事实。";

    private const string SlotRemark = "平台槽位：保存即生效（约 60 秒内）；系统默认提示词不支持删除，可编辑正文或恢复内置内容";

    public static AiAssetSeedBundle Assets => new(
        [
            new AiPromptSeed(
                1761400000000020100L,
                AiBuiltInAgent.SystemAssistantPromptKey,
                "系统助手提示词",
                SystemAssistantContent,
                "内置助手基础提示词，种子只补缺，不覆盖用户修改"),
            new AiPromptSeed(1761400000000020101L, AiPromptSlots.QueryCondense, "检索查询改写",
                AiPromptSlots.BuiltIn(AiPromptSlots.QueryCondense), SlotRemark),
            new AiPromptSeed(1761400000000020102L, AiPromptSlots.QueryExpand, "检索查询扩展",
                AiPromptSlots.BuiltIn(AiPromptSlots.QueryExpand), SlotRemark),
            new AiPromptSeed(1761400000000020103L, AiPromptSlots.ContextSummary, "上下文摘要",
                AiPromptSlots.BuiltIn(AiPromptSlots.ContextSummary), SlotRemark),
            new AiPromptSeed(1761400000000020104L, AiPromptSlots.FollowUp, "追问推荐",
                AiPromptSlots.BuiltIn(AiPromptSlots.FollowUp), SlotRemark),
            // 会话工作模式协议（plan/ask）与长期记忆召回包装：正文取自 AiPromptSlots，与代码回退值同源
            new AiPromptSeed(1761400000000020105L, AiPromptSlots.WorkPlan, "会话工作模式 · Plan",
                AiPromptSlots.BuiltIn(AiPromptSlots.WorkPlan), SlotRemark),
            new AiPromptSeed(1761400000000020106L, AiPromptSlots.WorkAsk, "会话工作模式 · Ask",
                AiPromptSlots.BuiltIn(AiPromptSlots.WorkAsk), SlotRemark),
            new AiPromptSeed(1761400000000020107L, AiPromptSlots.MemoryRecall, "长期记忆召回包装",
                AiPromptSlots.BuiltIn(AiPromptSlots.MemoryRecall), SlotRemark)
        ],
        new AiAgentSeed(
            1761400000000020110L,
            AiBuiltInAgent.SystemAssistantKey,
            "系统助手",
            "系统内置的通用问答助手",
            true,
            "admin,biz,app",
            "lucide:bot"),
        new AiAgentVersionSeed(
            1761400000000020120L,
            1761400000000020110L,
            1,
            new AiAgentSnapshot(
                "single",
                AiBuiltInAgent.DefaultModelKey,
                new AiAgentPromptSnapshot(AiBuiltInAgent.SystemAssistantPromptKey, 1, SystemAssistantContent),
                new AiAgentModelParameters(0.3, null, 4_096),
                new AiAgentKnowledgeConfig(false),
                new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig("你好，我是系统助手，有什么可以帮你？"))),
        ProviderModelPresets());

    /// <summary>模型模板预设起始 ID（1761400000000020200 起，只补缺、固定 ID）。</summary>
    private const long ProviderModelPresetIdStart = 1761400000000020200L;

    /// <summary>
    /// 内置模型模板预设，与前端 views/ai/model/provider-presets.ts 对齐（供应商 + OpenAI 兼容根地址 + 官方文档 + 上游模型名/用途/维度）；
    /// 只放长期稳定模型名，套用时可手改，后端不对 provider 做强枚举校验。
    /// </summary>
    private static List<AiProviderModelPresetSeed> ProviderModelPresets()
    {
        var providers = new (string Provider, string BaseUrl, string DocsUrl,
            (string Type, string Name, int? Dimension)[] Models)[]
        {
            ("deepseek", "https://api.deepseek.com/v1",
                "https://api-docs.deepseek.com/zh-cn/quick_start/pricing",
                [("Chat", "deepseek-v4-pro", null), ("Chat", "deepseek-flash", null)]),
            ("qwen", "https://dashscope.aliyuncs.com/compatible-mode/v1",
                "https://help.aliyun.com/zh/model-studio/core-concepts",
                [
                    ("Chat", "qwen4-max", null), ("Chat", "qwen3.7-plus", null), ("Chat", "qwen3.8-flash", null),
                    ("Embedding", "text-embedding-v4", 1024), ("Embedding", "text-embedding-v3", 1024)
                ]),
            ("zhipu", "https://open.bigmodel.cn/api/paas/v4",
                "https://docs.bigmodel.cn/cn/guide/start/model-overview",
                [
                    ("Chat", "glm-5.3", null), ("Chat", "glm-5.3-flash", null), ("Chat", "glm-4.7-flash", null),
                    ("Embedding", "embedding-3", 2048), ("Rerank", "rerank", null)
                ]),
            ("moonshot", "https://api.moonshot.cn/v1", "https://platform.kimi.com/docs",
                [
                    ("Chat", "kimi-k3.1-pro", null), ("Chat", "kimi-k3.1-pro-highspeed", null),
                    ("Chat", "kimi-k3", null)
                ]),
            ("siliconflow", "https://api.siliconflow.cn/v1", "https://docs.siliconflow.cn/",
                [
                    ("Chat", "deepseek-ai/DeepSeek-V4-Pro", null),
                    ("Chat", "Qwen/Qwen3-VL-32B-Instruct", null),
                    ("Chat", "zai/GLM-5.3", null),
                    ("Embedding", "BAAI/bge-m3", 1024),
                    ("Rerank", "BAAI/bge-reranker-v2-m3", null)
                ]),
            ("volces", "https://ark.cn-beijing.volces.com/api/v3",
                "https://www.volcengine.com/docs/82379",
                [
                    ("Chat", "doubao-seed-2-1-pro-260915", null),
                    ("Chat", "doubao-seed-2-1-lite-260915", null)
                ]),
            ("hunyuan", "https://tokenhub.tencentmaas.com/v1",
                "https://cloud.tencent.com/document/product/1823/130079",
                [("Chat", "hy4", null), ("Chat", "hy4-flash", null), ("Chat", "hy3", null)]),
            ("qianfan", "https://qianfan.baidubce.com/v2",
                "https://cloud.baidu.com/doc/qianfan-docs/s/7m95lyy43",
                [
                    ("Chat", "ernie-5.1", null), ("Chat", "ernie-5.5-flash-preview", null),
                    ("Chat", "deepseek-v4-pro", null)
                ]),
            ("minimax", "https://api.minimaxi.com/v1", "https://platform.minimaxi.com/document",
                [("Chat", "MiniMax-M3", null), ("Chat", "MiniMax-M3.1-Flash", null)]),
            ("antling", "https://api.ant-ling.com/v1", "https://developer.ant-ling.com/zh-CN/docs",
                [
                    ("Chat", "Ling-3.2-flash", null), ("Chat", "Ling-3.1-flash", null),
                    ("Chat", "Ling-3.0-flash-VL", null), ("Chat", "Ling-3.0-flash", null),
                    ("Chat", "Ling-3.0-tiny", null)
                ]),
            ("stepfun", "https://api.stepfun.com/v1",
                "https://platform.stepfun.com/docs/zh/guides/developer/openai",
                [
                    ("Chat", "step-5-preview", null), ("Chat", "step-3.7-flash", null),
                    ("Chat", "step-3.5-flash", null)
                ]),
            ("ollama", "http://localhost:11434/v1",
                "https://github.com/ollama/ollama/blob/main/docs/openai.md",
                [
                    ("Chat", "qwen3:8b", null), ("Chat", "gpt-oss:20b", null), ("Chat", "gemma3:12b", null),
                    ("Embedding", "nomic-embed-text", 768), ("Embedding", "bge-m3", 1024)
                ]),
            ("openai", "https://api.openai.com/v1",
                "https://platform.openai.com/docs/api-reference",
                [
                    ("Chat", "gpt-4o", null), ("Chat", "gpt-4o-mini", null),
                    ("Embedding", "text-embedding-3-small", 1536), ("Embedding", "text-embedding-3-large", 3072)
                ])
        };

        var seeds = new List<AiProviderModelPresetSeed>();
        var id = ProviderModelPresetIdStart;
        foreach (var provider in providers)
        {
            for (var index = 0; index < provider.Models.Length; index++)
            {
                var model = provider.Models[index];
                // SupportsTools 一律 false：模板只决定“填什么”，不决定“允许什么”，套用后用户可手改
                seeds.Add(new AiProviderModelPresetSeed(id++, provider.Provider, model.Type, model.Name,
                    model.Dimension, false, provider.BaseUrl, provider.DocsUrl, index + 1));
            }
        }

        return seeds;
    }
}
