namespace RuoYi.Infrastructure.Install;

/// <summary>菜单种子行（安装向导初始化基础数据时使用）。</summary>
internal sealed record MenuSeed(
    long Id,
    long ParentId,
    string Name,
    int Order,
    string Type,
    string? Path,
    string? Component,
    string? Perms,
    string? Icon,
    bool Hidden = false);

/// <summary>部门种子。</summary>
internal sealed record DeptSeed(long Id, long ParentId, string Ancestors, string Name, int Order);

/// <summary>岗位种子。</summary>
internal sealed record PostSeed(long Id, long DeptId, string PostCode, string PostName, int Sort, string? Remark = null);

/// <summary>角色种子（不含内置超级管理员）。</summary>
internal sealed record RoleSeed(long Id, string Name, string Key, int Sort, string DataScope, string? Remark = null);

/// <summary>演示用户种子。</summary>
internal sealed record DemoUserSeed(long Id, long DeptId, string UserName, string NickName, long RoleId, string Password);

/// <summary>字典类型种子。</summary>
internal sealed record DictTypeSeed(long Id, string Name, string Type);

/// <summary>字典数据种子。</summary>
internal sealed record DictDataSeed(long Id, string Type, string Label, string Value, int Sort, string? ListClass = null, string? CssClass = null, bool Default = false);

/// <summary>系统参数种子。</summary>
internal sealed record ConfigSeed(long Id, string Name, string Key, string Value, string Type = "Y", string? Remark = null);

/// <summary>
/// 安装向导基础数据种子定义。
/// 主键、层级与权限字符均对照源端 Java 项目 script/sql/ry_vue.sql、ry_workflow.sql，
/// 便于外部调度/工作流种子脚本按既有父级 ID 追加数据，也保证文档中的角色权限修复脚本可直接生效。
/// </summary>
internal static class InstallSeedData
{
    /// <summary>数据版本（写入报告与 sys_config）。</summary>
    public const string SeedVersion = "1.2.0";

    /// <summary>安装完成标记参数键（用于识别数据库已完成安装）。</summary>
    public const string InstallTimeKey = "sys.install.time";

    /// <summary>安装版本参数键。</summary>
    public const string InstallVersionKey = "sys.install.version";

    /// <summary>演示账号统一初始密码（对照源端 ry_vue.sql 的 test/test1）。</summary>
    public const string DemoUserPassword = "666666";

    // —— 部门（对照源端 sys_dept） ——

    public const long RootDeptId = 1761000000000000100L;
    public const long AdminDeptId = 1761000000000000103L;
    public const long DeptScopeUserDeptId = 1761000000000000108L;
    public const long SelfScopeUserDeptId = 1761000000000000102L;

    public static IReadOnlyList<DeptSeed> Depts =>
    [
        new(RootDeptId, 0, "0", "XXX科技", 0),
        new(1761000000000000101L, RootDeptId, "0,1761000000000000100", "深圳总公司", 1),
        new(1761000000000000102L, RootDeptId, "0,1761000000000000100", "长沙分公司", 2),
        new(AdminDeptId, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "研发部门", 1),
        new(1761000000000000104L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "市场部门", 2),
        new(1761000000000000105L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "测试部门", 3),
        new(1761000000000000106L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "财务部门", 4),
        new(1761000000000000107L, 1761000000000000101L, "0,1761000000000000100,1761000000000000101", "运维部门", 5),
        new(DeptScopeUserDeptId, 1761000000000000102L, "0,1761000000000000100,1761000000000000102", "市场部门", 1),
        new(1761000000000000109L, 1761000000000000102L, "0,1761000000000000100,1761000000000000102", "财务部门", 2)
    ];

    // —— 岗位（对照源端 sys_post） ——

    public const long DefaultPostId = 1761200000000000001L;

    /// <summary>岗位（管理员默认关联董事长岗位，与源端一致）。</summary>
    public static IReadOnlyList<PostSeed> Posts =>
    [
        new(DefaultPostId, AdminDeptId, "ceo", "董事长", 1),
        new(1761200000000000002L, RootDeptId, "se", "项目经理", 2),
        new(1761200000000000003L, RootDeptId, "hr", "人力资源", 3),
        new(1761200000000000004L, RootDeptId, "user", "普通员工", 4)
    ];

    // —— 角色（对照源端 sys_role；超级管理员由安装步骤单独创建） ——

    public const long DeptScopeRoleId = 1761300000000000003L;
    public const long SelfScopeRoleId = 1761300000000000004L;

    public static IReadOnlyList<RoleSeed> ExtraRoles =>
    [
        new(DeptScopeRoleId, "本部门及以下", "test1", 3, "4", "演示角色：本部门及以下数据权限"),
        new(SelfScopeRoleId, "仅本人", "test2", 4, "5", "演示角色：仅本人数据权限")
    ];

    // —— 演示用户（对照源端 sys_user：test/test1） ——

    public static IReadOnlyList<DemoUserSeed> DemoUsers =>
    [
        new(1761100000000000003L, DeptScopeUserDeptId, "test", "本部门及以下 密码666666", DeptScopeRoleId, DemoUserPassword),
        new(1761100000000000004L, SelfScopeUserDeptId, "test1", "仅本人 密码666666", SelfScopeRoleId, DemoUserPassword)
    ];

    // —— 菜单主键（对照源端 sys_menu，固定值保证重复安装幂等） ——

    private const long SystemDir = 1761400000000000001L;
    private const long MonitorDir = 1761400000000000002L;
    private const long ToolDir = 1761400000000000003L;
    public const long WorkflowDirId = 1761400000000011616L;
    public const long TaskDirId = 1761400000000011618L;

    private const long LogDir = 1761400000000000108L;
    private const long OperLogMenu = 1761400000000000500L;
    private const long LoginLogMenu = 1761400000000000501L;
    private const long OnlineMenu = 1761400000000000109L;
    private const long CacheMenu = 1761400000000000113L;
    private const long OssMenu = 1761400000000000118L;
    private const long ClientMenu = 1761400000000000123L;
    private const long OssConfigMenu = 1761400000000000133L;
    private const long GenMenu = 1761400000000000115L;
    private const long GenEditMenu = 1761400000000000116L;
    private const long NoticeMenu = 1761400000000000107L;
    private const long WorkflowMonitorDir = 1761400000000011630L;
    private const long TaskWaitingMenu = 1761400000000011631L;

    /// <summary>全部菜单（目录 / 菜单 / 按钮）。</summary>
    public static IReadOnlyList<MenuSeed> Menus
    {
        get
        {
            var list = new List<MenuSeed>
            {
                // 一级菜单
                new(SystemDir, 0, "系统管理", 1, "M", "system", null, null, "lucide:settings"),
                new(MonitorDir, 0, "系统监控", 3, "M", "monitor", null, null, "lucide:activity"),
                new(ToolDir, 0, "系统工具", 4, "M", "tool", null, null, "lucide:wrench"),
                new(WorkflowDirId, 0, "工作流", 6, "M", "workflow", null, null, "lucide:workflow"),
                new(TaskDirId, 0, "我的任务", 7, "M", "task", null, null, "lucide:list-checks"),

                // 系统管理
                new(1761400000000000100L, SystemDir, "用户管理", 1, "C", "user", "system/user/index", "system:user:list", "lucide:users"),
                new(1761400000000000101L, SystemDir, "角色管理", 2, "C", "role", "system/role/index", "system:role:list", "lucide:shield"),
                new(1761400000000000102L, SystemDir, "菜单管理", 3, "C", "menu", "system/menu/index", "system:menu:list", "lucide:menu"),
                new(1761400000000000103L, SystemDir, "部门管理", 4, "C", "dept", "system/dept/index", "system:dept:list", "lucide:building-2"),
                new(1761400000000000104L, SystemDir, "岗位管理", 5, "C", "post", "system/post/index", "system:post:list", "lucide:briefcase"),
                new(1761400000000000105L, SystemDir, "字典管理", 6, "C", "dict", "system/dict/index", "system:dict:list", "lucide:book-open"),
                new(1761400000000000106L, SystemDir, "参数设置", 7, "C", "config", "system/config/index", "system:config:list", "lucide:sliders"),
                new(NoticeMenu, SystemDir, "通知公告", 8, "C", "notice", "system/notice/index", "system:notice:list", "lucide:bell"),
                new(LogDir, SystemDir, "日志管理", 9, "M", "log", null, null, "lucide:file-text"),
                new(OssMenu, SystemDir, "文件管理", 10, "C", "oss", "system/oss/index", "system:oss:list", "lucide:folder-open"),
                new(ClientMenu, SystemDir, "客户端管理", 11, "C", "client", "system/client/index", "system:client:list", "lucide:plug"),
                new(OssConfigMenu, SystemDir, "文件配置管理", 12, "C", "oss-config/index", "system/oss-config/index", "system:ossConfig:list", "lucide:cloud", Hidden: true),
                new(1761400000000000130L, SystemDir, "分配用户", 2, "C", "role-auth/user/:roleId", "system/role/authUser", "system:role:edit", "#", Hidden: true),
                new(1761400000000000131L, SystemDir, "分配角色", 1, "C", "user-auth/role/:userId", "system/user/authRole", "system:user:edit", "#", Hidden: true),

                // 系统监控
                new(OnlineMenu, MonitorDir, "在线用户", 1, "C", "online", "monitor/online/index", "monitor:online:list", "lucide:radio"),
                new(CacheMenu, MonitorDir, "缓存监控", 5, "C", "cache", "monitor/cache/index", "monitor:cache:list", "lucide:cpu"),
                new(1761400000000000117L, MonitorDir, "Admin监控", 5, "C", "admin", "monitor/admin/index", "monitor:admin:list", "lucide:dashboard"),
                new(1761400000000000120L, MonitorDir, "任务调度中心", 6, "C", "snailjob", "monitor/snailjob/index", "monitor:snailjob:list", "lucide:clock"),
                new(1761400000000000121L, MonitorDir, "AI控制台", 7, "C", "snailai", "monitor/snailai/index", "monitor:snailai:list", "lucide:bot"),

                // 日志管理
                new(OperLogMenu, LogDir, "操作日志", 1, "C", "operlog", "monitor/operlog/index", "monitor:operlog:list", "lucide:activity"),
                new(LoginLogMenu, LogDir, "登录日志", 2, "C", "logininfo", "monitor/logininfo/index", "monitor:logininfo:list", "lucide:log-in"),

                // 系统工具
                new(GenMenu, ToolDir, "代码生成", 2, "C", "gen", "tool/gen/index", "tool:gen:list", "lucide:code"),
                new(GenEditMenu, ToolDir, "修改生成配置", 2, "C", "gen-edit/index/:tableId", "tool/gen/editTable", "tool:gen:edit", "#", Hidden: true),

                // 工作流
                new(1761400000000011622L, WorkflowDirId, "流程分类", 1, "C", "category", "workflow/category/index", "workflow:category:list", "lucide:layers"),
                new(1761400000000011801L, WorkflowDirId, "流程表达式", 2, "C", "spel", "workflow/spel/index", "workflow:spel:list", "lucide:variable"),
                new(1761400000000011620L, WorkflowDirId, "流程定义", 3, "C", "processDefinition", "workflow/processDefinition/index", "workflow:definition:list", "lucide:git-branch"),
                new(WorkflowMonitorDir, WorkflowDirId, "流程监控", 4, "M", "processMonitor", null, null, "lucide:monitor"),
                new(1761400000000011621L, WorkflowMonitorDir, "流程实例", 1, "C", "processInstance", "workflow/processInstance/index", "workflow:instance:list", "lucide:git-commit"),
                new(TaskWaitingMenu, WorkflowMonitorDir, "待办任务", 2, "C", "allTaskWaiting", "workflow/task/allTaskWaiting", "workflow:task:list", "lucide:clipboard-list"),
                new(1761400000000011700L, WorkflowDirId, "流程设计", 5, "C", "design/index", "workflow/processDefinition/design", "workflow:definition:edit", "#", Hidden: true),
                new(1761400000000011701L, WorkflowDirId, "请假申请表单", 6, "C", "leaveEdit/index", "workflow/leave/leaveEdit", "workflow:leave:edit", "#", Hidden: true),
                new(1761400000000011638L, WorkflowDirId, "请假申请", 7, "C", "leave", "workflow/leave/index", "workflow:leave:list", "lucide:calendar-off"),

                // 我的任务
                new(1761400000000011629L, TaskDirId, "我发起的", 1, "C", "myDocument", "workflow/task/myDocument", "workflow:instance:currentList", "lucide:send"),
                new(1761400000000011619L, TaskDirId, "我的待办", 2, "C", "taskWaiting", "workflow/task/taskWaiting", "workflow:task:list", "lucide:inbox"),
                new(1761400000000011632L, TaskDirId, "我的已办", 3, "C", "taskFinish", "workflow/task/taskFinish", "workflow:task:list", "lucide:check-circle"),
                new(1761400000000011633L, TaskDirId, "我的抄送", 4, "C", "taskCopyList", "workflow/task/taskCopyList", "workflow:task:list", "lucide:copy")
            };

            list.AddRange(BuildButtons());
            return list;
        }
    }

    /// <summary>按已启用模块过滤菜单；工作流模块未启用时不初始化其菜单与字典。</summary>
    public static IReadOnlyList<MenuSeed> GetMenus(bool includeWorkflow)
    {
        var menus = Menus;
        if (includeWorkflow)
        {
            return menus;
        }

        var workflowIds = new HashSet<long> { WorkflowDirId, TaskDirId };
        bool added;
        do
        {
            added = false;
            foreach (var menu in menus)
            {
                if (workflowIds.Contains(menu.ParentId) && workflowIds.Add(menu.Id))
                {
                    added = true;
                }
            }
        } while (added);

        return menus.Where(m => !workflowIds.Contains(m.Id)).ToList();
    }

    /// <summary>“仅本人”角色的自助菜单范围（对照源端 test2 的数据权限演示场景）。</summary>
    public static IReadOnlyCollection<long> SelfServiceMenuIds { get; } =
    [
        WorkflowDirId,
        TaskDirId,
        1761400000000011619L, // 我的待办
        1761400000000011629L, // 我发起的
        1761400000000011632L, // 我的已办
        1761400000000011633L, // 我的抄送
        1761400000000011638L, // 请假申请
        1761400000000011660L, // 待办任务修改（申请人提交自己的申请任务）
        1761400000000011701L, // 请假申请表单
        1761400000000011639L, // 请假查询
        1761400000000011640L, // 请假新增
        1761400000000011641L, // 请假修改
        1761400000000011642L, // 请假删除
        1761400000000011643L  // 请假导出
    ];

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
            // 操作日志
            Btn(1761400000000001040L, OperLogMenu, "操作查询", "monitor:operlog:query", 1),
            Btn(1761400000000001041L, OperLogMenu, "操作删除", "monitor:operlog:remove", 2),
            Btn(1761400000000001042L, OperLogMenu, "日志导出", "monitor:operlog:export", 4),
            // 登录日志
            Btn(1761400000000001043L, LoginLogMenu, "登录查询", "monitor:logininfo:query", 1),
            Btn(1761400000000001044L, LoginLogMenu, "登录删除", "monitor:logininfo:remove", 2),
            Btn(1761400000000001045L, LoginLogMenu, "日志导出", "monitor:logininfo:export", 3),
            Btn(1761400000000001050L, LoginLogMenu, "账户解锁", "monitor:logininfo:unlock", 4),
            // 在线用户
            Btn(1761400000000001046L, OnlineMenu, "在线查询", "monitor:online:query", 1),
            Btn(1761400000000001047L, OnlineMenu, "批量强退", "monitor:online:batchLogout", 2),
            Btn(1761400000000001048L, OnlineMenu, "单条强退", "monitor:online:forceLogout", 3),
            // 缓存监控
            Btn(1761400000000019001L, CacheMenu, "缓存清除", "monitor:cache:remove", 1),
            // 代码生成
            Btn(1761400000000001055L, GenMenu, "生成查询", "tool:gen:query", 1),
            Btn(1761400000000001056L, GenMenu, "生成修改", "tool:gen:edit", 2),
            Btn(1761400000000001057L, GenMenu, "生成删除", "tool:gen:remove", 3),
            Btn(1761400000000001058L, GenMenu, "导入代码", "tool:gen:import", 4),
            Btn(1761400000000001059L, GenMenu, "预览代码", "tool:gen:preview", 5),
            Btn(1761400000000001060L, GenMenu, "生成代码", "tool:gen:code", 6),
            // 文件管理
            Btn(1761400000000001600L, OssMenu, "文件查询", "system:oss:query", 1),
            Btn(1761400000000001601L, OssMenu, "文件上传", "system:oss:upload", 2),
            Btn(1761400000000001602L, OssMenu, "文件下载", "system:oss:download", 3),
            Btn(1761400000000001603L, OssMenu, "文件删除", "system:oss:remove", 4),
            Btn(1761400000000001620L, OssMenu, "配置查询", "system:ossConfig:list", 5),
            Btn(1761400000000001621L, OssMenu, "配置添加", "system:ossConfig:add", 6),
            Btn(1761400000000001622L, OssMenu, "配置编辑", "system:ossConfig:edit", 7),
            Btn(1761400000000001623L, OssMenu, "配置删除", "system:ossConfig:remove", 8),
            // 客户端管理
            Btn(1761400000000001061L, ClientMenu, "客户端管理查询", "system:client:query", 1),
            Btn(1761400000000001062L, ClientMenu, "客户端管理新增", "system:client:add", 2),
            Btn(1761400000000001063L, ClientMenu, "客户端管理修改", "system:client:edit", 3),
            Btn(1761400000000001064L, ClientMenu, "客户端管理删除", "system:client:remove", 4),
            Btn(1761400000000001065L, ClientMenu, "客户端管理导出", "system:client:export", 5),
            // 流程分类
            Btn(1761400000000011623L, 1761400000000011622L, "流程分类查询", "workflow:category:query", 1),
            Btn(1761400000000011624L, 1761400000000011622L, "流程分类新增", "workflow:category:add", 2),
            Btn(1761400000000011625L, 1761400000000011622L, "流程分类修改", "workflow:category:edit", 3),
            Btn(1761400000000011626L, 1761400000000011622L, "流程分类删除", "workflow:category:remove", 4),
            Btn(1761400000000011627L, 1761400000000011622L, "流程分类导出", "workflow:category:export", 5),
            // 流程定义
            Btn(1761400000000011644L, 1761400000000011620L, "流程定义查询", "workflow:definition:query", 1),
            Btn(1761400000000011645L, 1761400000000011620L, "流程定义新增", "workflow:definition:add", 2),
            Btn(1761400000000011646L, 1761400000000011620L, "流程定义修改", "workflow:definition:edit", 3),
            Btn(1761400000000011647L, 1761400000000011620L, "流程定义删除", "workflow:definition:remove", 4),
            Btn(1761400000000011648L, 1761400000000011620L, "流程定义导出", "workflow:definition:export", 5),
            Btn(1761400000000011649L, 1761400000000011620L, "流程定义导入", "workflow:definition:import", 6),
            Btn(1761400000000011650L, 1761400000000011620L, "流程定义发布", "workflow:definition:publish", 7),
            Btn(1761400000000011651L, 1761400000000011620L, "流程定义复制", "workflow:definition:copy", 8),
            Btn(1761400000000011652L, 1761400000000011620L, "流程定义激活/挂起", "workflow:definition:active", 9),
            // 流程实例
            Btn(1761400000000011653L, 1761400000000011621L, "流程实例查询", "workflow:instance:query", 1),
            Btn(1761400000000011654L, 1761400000000011621L, "流程变量查询", "workflow:instance:variableQuery", 2),
            Btn(1761400000000011655L, 1761400000000011621L, "流程变量修改", "workflow:instance:variable", 3),
            Btn(1761400000000011656L, 1761400000000011621L, "流程实例激活/挂起", "workflow:instance:active", 4),
            Btn(1761400000000011657L, 1761400000000011621L, "流程实例删除", "workflow:instance:remove", 5),
            Btn(1761400000000011658L, 1761400000000011621L, "流程实例作废", "workflow:instance:invalid", 6),
            Btn(1761400000000011659L, 1761400000000011621L, "流程实例撤销", "workflow:instance:cancel", 7),
            // 流程表达式
            Btn(1761400000000011802L, 1761400000000011801L, "流程表达式查询", "workflow:spel:query", 1),
            Btn(1761400000000011803L, 1761400000000011801L, "流程表达式新增", "workflow:spel:add", 2),
            Btn(1761400000000011804L, 1761400000000011801L, "流程表达式修改", "workflow:spel:edit", 3),
            Btn(1761400000000011805L, 1761400000000011801L, "流程表达式删除", "workflow:spel:remove", 4),
            Btn(1761400000000011806L, 1761400000000011801L, "流程表达式导出", "workflow:spel:export", 5),
            // 待办任务（管理端）
            Btn(1761400000000011660L, TaskWaitingMenu, "待办任务修改", "workflow:task:edit", 1),
            // 请假申请
            Btn(1761400000000011639L, 1761400000000011638L, "请假查询", "workflow:leave:query", 1),
            Btn(1761400000000011640L, 1761400000000011638L, "请假新增", "workflow:leave:add", 2),
            Btn(1761400000000011641L, 1761400000000011638L, "请假修改", "workflow:leave:edit", 3),
            Btn(1761400000000011642L, 1761400000000011638L, "请假删除", "workflow:leave:remove", 4),
            Btn(1761400000000011643L, 1761400000000011638L, "请假导出", "workflow:leave:export", 5)
        ];
    }

    // —— 字典 ——

    public static IReadOnlyList<DictTypeSeed> DictTypes =>
    [
        new(1761600000000000001L, "系统开关", "sys_normal_disable"),
        new(1761600000000000002L, "用户性别", "sys_user_sex"),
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
        new(1761600000000000012L, "权限桶类型", "oss_access_policy")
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
            Add("sys_user_sex", ("男", "0", null), ("女", "1", null), ("未知", "2", null));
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

            return list;
        }
    }

    // —— 工作流字典（与 db/seeds/workflow_dict_mysql.sql 保持一致，随模块启用初始化） ——

    public static IReadOnlyList<DictTypeSeed> WorkflowDictTypes =>
    [
        new(2100, "流程业务状态", "wf_business_status"),
        new(2101, "流程任务状态", "wf_task_status"),
        new(2102, "请假类型", "leave_type"),
        new(2103, "表单类型", "wf_form_type")
    ];

    public static IReadOnlyList<DictDataSeed> WorkflowDictData =>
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
        new(2140, "leave_type", "事假", "1", 1, "info", Default: true),
        new(2141, "leave_type", "病假", "2", 2, "info"),
        new(2142, "leave_type", "年假", "3", 3, "info"),
        new(2143, "leave_type", "调休", "4", 4, "info"),
        new(2144, "leave_type", "婚假", "5", 5, "info"),
        new(2145, "leave_type", "产假", "6", 6, "info"),
        new(2146, "leave_type", "丧假", "7", 7, "info"),
        new(2150, "wf_form_type", "内置表单", "0", 1, "primary", Default: true),
        new(2151, "wf_form_type", "外挂表单", "1", 2, "info")
    ];

    // —— 系统参数 ——

    public static IReadOnlyList<ConfigSeed> Configs =>
    [
        new(1761700000000000001L, "账号自助-验证码开关", "sys.account.captchaEnabled", "false"),
        new(1761700000000000002L, "账号自助-是否开启用户注册功能", "sys.account.registerUser", "false"),
        new(1761700000000000003L, "OSS 预览列表资源开关", "sys.oss.previewListResource", "true"),
        new(1761700000000000004L, "安装数据版本", InstallVersionKey, SeedVersion),
        // 用户批量导入的实际读取点（SysUserImport），缺省会静默回退到 123456
        new(1761700000000000006L, "用户管理-账号初始密码", "sys.user.initPassword", "123456",
            Remark: "新增用户/导入用户未填写密码时使用")
    ];

    // —— 客户端 ——

    public const long DefaultClientRowId = 1761800000000000001L;

    public const string DefaultClientId = "e5cd7e4891bf95d1d19206ce24a7b32e";
}
