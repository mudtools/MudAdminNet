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

/// <summary>岗位种子。</summary>
internal sealed record PostSeed(long Id, long DeptId, string PostCode, string PostName, int Sort, string? Remark = null);

/// <summary>字典类型种子。</summary>
internal sealed record DictTypeSeed(long Id, string Name, string Type);

/// <summary>字典数据种子。</summary>
internal sealed record DictDataSeed(long Id, string Type, string Label, string Value, int Sort, string? ListClass = null, string? CssClass = null, bool Default = false);

/// <summary>系统参数种子。</summary>
internal sealed record ConfigSeed(long Id, string Name, string Key, string Value, string Type = "Y", string? Remark = null);

/// <summary>
/// 安装向导基础数据种子定义。
/// 菜单 ID 与源端惯例保持一致（系统管理=…001、系统监控=…002、系统工具=…003），
/// 便于外部调度/工作流种子脚本按既有父级 ID 追加数据。
/// </summary>
internal static class InstallSeedData
{
    /// <summary>数据版本（写入报告与 sys_config）。</summary>
    public const string SeedVersion = "1.1.0";

    /// <summary>安装完成标记参数键（用于识别数据库已完成安装）。</summary>
    public const string InstallTimeKey = "sys.install.time";

    /// <summary>安装版本参数键。</summary>
    public const string InstallVersionKey = "sys.install.version";

    // —— 部门 ——

    public const long RootDeptId = 1761000000000000100L;
    public const long DevDeptId = 1761000000000000101L;
    public const long MarketDeptId = 1761000000000000102L;
    public const long TestDeptId = 1761000000000000103L;

    public static IReadOnlyList<(long Id, long ParentId, string Name, int Order)> Depts =>
    [
        (RootDeptId, 0, "若依科技", 0),
        (DevDeptId, RootDeptId, "研发部门", 1),
        (MarketDeptId, RootDeptId, "市场部门", 2),
        (TestDeptId, RootDeptId, "测试部门", 3)
    ];

    // —— 岗位 ——

    public const long DefaultPostId = 1761900000000000001L;

    /// <summary>岗位（挂根部门；管理员默认关联第一个岗位）。</summary>
    public static IReadOnlyList<PostSeed> Posts =>
    [
        new(DefaultPostId, RootDeptId, "ceo", "董事长", 1),
        new(1761900000000000002L, RootDeptId, "se", "项目经理", 2),
        new(1761900000000000003L, RootDeptId, "hr", "人力资源", 3),
        new(1761900000000000004L, RootDeptId, "user", "普通员工", 4)
    ];

    // —— 菜单主键（固定值，保证重复安装幂等） ——

    private const long SystemDir = 1761400000000000001L;
    private const long MonitorDir = 1761400000000000002L;
    private const long ToolDir = 1761400000000000003L;
    public const long WorkflowDirId = 1761400000000000004L;

    /// <summary>全部菜单（目录 / 菜单 / 按钮）。</summary>
    public static IReadOnlyList<MenuSeed> Menus
    {
        get
        {
            var list = new List<MenuSeed>
            {
                // 系统管理
                new(SystemDir, 0, "系统管理", 1, "M", "system", null, null, "lucide:settings"),
                new(1761400000000000100L, SystemDir, "用户管理", 1, "C", "user", "system/user/index", "system:user:list", "lucide:users"),
                new(1761400000000000101L, SystemDir, "角色管理", 2, "C", "role", "system/role/index", "system:role:list", "lucide:shield"),
                new(1761400000000000102L, SystemDir, "菜单管理", 3, "C", "menu", "system/menu/index", "system:menu:list", "lucide:menu"),
                new(1761400000000000103L, SystemDir, "部门管理", 4, "C", "dept", "system/dept/index", "system:dept:list", "lucide:building-2"),
                new(1761400000000000104L, SystemDir, "岗位管理", 5, "C", "post", "system/post/index", "system:post:list", "lucide:briefcase"),
                new(1761400000000000105L, SystemDir, "字典管理", 6, "C", "dict", "system/dict/index", "system:dict:list", "lucide:book-open"),
                new(1761400000000000106L, SystemDir, "参数设置", 7, "C", "config", "system/config/index", "system:config:list", "lucide:sliders"),
                new(1761400000000000107L, SystemDir, "通知公告", 8, "C", "notice", "system/notice/index", "system:notice:list", "lucide:bell"),
                new(1761400000000000108L, SystemDir, "日志管理", 9, "M", "log", null, null, "lucide:file-text"),
                new(1761400000000000109L, 1761400000000000108L, "操作日志", 1, "C", "operlog", "monitor/operlog/index", "monitor:operlog:list", "lucide:activity"),
                new(1761400000000000110L, 1761400000000000108L, "登录日志", 2, "C", "logininfo", "monitor/logininfo/index", "monitor:logininfo:list", "lucide:log-in"),
                new(1761400000000000111L, SystemDir, "文件管理", 10, "C", "oss", "system/oss/index", "system:oss:list", "lucide:folder-open"),
                new(1761400000000000112L, SystemDir, "客户端管理", 11, "C", "client", "system/client/index", "system:client:list", "lucide:plug"),
                new(1761400000000000113L, SystemDir, "OSS 配置", 12, "C", "oss-config/index", "system/oss-config/index", "system:ossConfig:list", "lucide:cloud"),

                // 系统监控
                new(MonitorDir, 0, "系统监控", 2, "M", "monitor", null, null, "lucide:activity"),
                new(1761400000000000301L, MonitorDir, "在线用户", 1, "C", "online", "monitor/online/index", "monitor:online:list", "lucide:radio"),
                new(1761400000000000302L, MonitorDir, "缓存监控", 2, "C", "cache", "monitor/cache/index", "monitor:cache:list", "lucide:cpu"),

                // 系统工具
                new(ToolDir, 0, "系统工具", 3, "M", "tool", null, null, "lucide:wrench"),
                new(1761400000000000401L, ToolDir, "代码生成", 1, "C", "gen", "tool/gen/index", "tool:gen:list", "lucide:code"),
                new(1761400000000000402L, ToolDir, "代码生成编辑", 2, "C", "gen-edit/index/:tableId", "tool/gen/editTable", "tool:gen:edit", "#", Hidden: true),

                // 工作流
                new(WorkflowDirId, 0, "工作流", 4, "M", "workflow", null, null, "lucide:workflow"),
                new(1761400000000000501L, WorkflowDirId, "流程分类", 1, "C", "category", "workflow/category/index", "workflow:category:list", "lucide:layers"),
                new(1761400000000000502L, WorkflowDirId, "流程定义", 2, "C", "definition", "workflow/processDefinition/index", "workflow:definition:list", "lucide:git-branch"),
                new(1761400000000000503L, WorkflowDirId, "流程实例", 3, "C", "instance", "workflow/processInstance/index", "workflow:instance:list", "lucide:git-commit"),
                new(1761400000000000504L, WorkflowDirId, "流程任务", 4, "M", "task", null, null, "lucide:list-checks"),
                new(1761400000000000505L, 1761400000000000504L, "待办任务", 1, "C", "taskWaiting", "workflow/task/taskWaiting", "workflow:task:list", "lucide:clipboard-list"),
                new(1761400000000000506L, 1761400000000000504L, "已办任务", 2, "C", "taskFinish", "workflow/task/taskFinish", "workflow:task:list", "lucide:check-circle"),
                new(1761400000000000507L, 1761400000000000504L, "全部待办", 3, "C", "allTaskWaiting", "workflow/task/allTaskWaiting", "workflow:task:all", "lucide:inbox"),
                new(1761400000000000508L, 1761400000000000504L, "抄送我的", 4, "C", "taskCopyList", "workflow/task/taskCopyList", "workflow:task:list", "lucide:send"),
                new(1761400000000000509L, 1761400000000000504L, "我的文档", 5, "C", "myDocument", "workflow/task/myDocument", "workflow:instance:currentList", "lucide:file"),
                new(1761400000000000510L, WorkflowDirId, "请假申请", 5, "C", "leave", "workflow/leave/index", "workflow:leave:list", "lucide:calendar-off"),
                new(1761400000000000511L, WorkflowDirId, "表达式", 6, "C", "spel", "workflow/spel/index", "workflow:spel:list", "lucide:variable"),
                new(1761400000000000512L, WorkflowDirId, "流程设计", 7, "C", "design/index", "workflow/processDefinition/design", "workflow:definition:edit", "#", Hidden: true),
                new(1761400000000000513L, WorkflowDirId, "事件等待", 8, "C", "eventWait", "workflow/eventWait/index", "workflow:eventWait:list", "lucide:timer")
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

        var workflowIds = new HashSet<long> { WorkflowDirId };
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

    private static IEnumerable<MenuSeed> BuildButtons()
    {
        var rows = new List<MenuSeed>();
        var id = 1761400000000001000L;

        void Add(long parentId, string module, params string[] actions)
        {
            var order = 1;
            foreach (var action in actions)
            {
                rows.Add(new MenuSeed(id, parentId, ActionName(action), order++, "F", string.Empty, null, $"{module}:{action}", "#"));
                id++;
            }
        }

        Add(1761400000000000100L, "system:user", "query", "add", "edit", "remove", "export", "import", "resetPwd");
        Add(1761400000000000101L, "system:role", "query", "add", "edit", "remove", "export");
        Add(1761400000000000102L, "system:menu", "query", "add", "edit", "remove");
        Add(1761400000000000103L, "system:dept", "query", "add", "edit", "remove");
        Add(1761400000000000104L, "system:post", "query", "add", "edit", "remove", "export");
        Add(1761400000000000105L, "system:dict", "query", "add", "edit", "remove", "export");
        Add(1761400000000000106L, "system:config", "query", "add", "edit", "remove", "export");
        Add(1761400000000000107L, "system:notice", "query", "add", "edit", "remove", "export");
        Add(1761400000000000109L, "monitor:operlog", "export", "remove");
        Add(1761400000000000110L, "monitor:logininfo", "export", "remove", "unlock");
        Add(1761400000000000111L, "system:oss", "query", "upload", "download", "remove");
        Add(1761400000000000112L, "system:client", "query", "add", "edit", "remove", "export");
        Add(1761400000000000113L, "system:ossConfig", "add", "edit", "remove");
        Add(1761400000000000301L, "monitor:online", "forceLogout");
        Add(1761400000000000401L, "tool:gen", "query", "import", "edit", "remove", "preview", "code");
        Add(1761400000000000501L, "workflow:category", "query", "add", "edit", "remove", "export");
        Add(1761400000000000502L, "workflow:definition", "query", "add", "edit", "remove", "publish", "copy", "import", "export");
        Add(1761400000000000503L, "workflow:instance", "query", "remove", "cancel", "invalid", "active", "variable", "variableQuery");
        Add(1761400000000000505L, "workflow:task", "edit");
        Add(1761400000000000510L, "workflow:leave", "query", "add", "edit", "remove", "export");
        Add(1761400000000000511L, "workflow:spel", "query", "add", "edit", "remove");

        // 追加按钮必须排在末尾：按钮主键按顺序生成，插入中间会让既有库的 ID 整体漂移
        Add(1761400000000000302L, "monitor:cache", "remove");
        // 注意 module 只写到「模块:子模块」，动作由 Add 拼接：写成 workflow:definition:active 会得到 ...:active:active
        Add(1761400000000000502L, "workflow:definition", "active");
        Add(1761400000000000503L, "workflow:instance", "currentList");
        // 「全部待办/全部已办」的范围隔离码：与个人待办 workflow:task:list 分离，避免普通员工翻看全公司审批
        Add(1761400000000000505L, "workflow:task", "all");
        // 事件等待运维页按钮（控制器早已声明这三码，此前缺种子导致普通角色无法被授予）
        Add(1761400000000000513L, "workflow:eventWait", "query", "trigger");
        // 事件投递/定时扫描：供外部系统与运维补发使用，不再借用 workflow:instance:list
        Add(WorkflowDirId, "workflow:event", "message", "scan");

        return rows;
    }

    private static string ActionName(string action) => action switch
    {
        "query" => "查询",
        "add" => "新增",
        "edit" => "修改",
        "remove" => "删除",
        "export" => "导出",
        "import" => "导入",
        "resetPwd" => "重置密码",
        "upload" => "上传",
        "download" => "下载",
        "forceLogout" => "强退",
        "unlock" => "解锁",
        "code" => "生成代码",
        "preview" => "预览",
        "publish" => "发布",
        "copy" => "复制",
        "cancel" => "取消",
        "active" => "激活",
        "invalid" => "作废",
        "variable" => "变量",
        "variableQuery" => "变量查询",
        "currentList" => "当前流程",
        "all" => "全部查看",
        "trigger" => "手动触发",
        "message" => "消息投递",
        "scan" => "定时扫描",
        _ => action
    };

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
