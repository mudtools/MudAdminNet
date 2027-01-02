using System.Text.Json.Nodes;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.ContractTests;

/// <summary>
/// 核心种子权限一致性门禁（docs/需求说明-02-组织机构权限架构.md）：
/// <list type="bullet">
/// <item>种子里的按钮权限码必须被某个控制器动作使用（否则是孤儿权限点，永远授了也没用）；</item>
/// <item>反过来，AI 各域的权限码必须有对应按钮种子（否则超管之外无法授权）；</item>
/// <item>AI 配置 / AI 运营页统一挂在各自一级目录且可见（知识库已升级为一级目录、单独校验），权限码必须与 list 端点实际使用的一致。</item>
/// </list>
/// 说明：<c>SeedPermissionCoverageTests</c> 在 <c>MudAdmin.Modules.Workflow.Tests</c> 只覆盖 workflow 模块，
/// 核心段（含 <c>ai:*</c>）此前没有任何门禁，故在此补齐。
/// </summary>
public sealed class SeedPermissionCoverageTests
{
    private static readonly string[] UsageOverviewPermissions = ["ai:usage:list"];

    private static readonly string[] AgentPermissions =
    [
        "ai:agent:query", "ai:agent:add", "ai:agent:edit", "ai:agent:remove", "ai:agent:publish",
        "ai:agent:rollback", "ai:agent:archive"
    ];

    private static readonly string[] McpPermissions =
        ["ai:mcp:query", "ai:mcp:add", "ai:mcp:edit", "ai:mcp:remove", "ai:mcp:probe"];

    /// <summary>模板库：列表/预览/套用共用一个只读权限，写入仍由草稿命令的 ai:agent:* 把关</summary>
    private static readonly string[] TemplatePermissions = ["ai:template:list"];

    /// <summary>核心种子中全部"按钮"权限码</summary>
    private static HashSet<string> SeededButtonPermissions()
        => InstallSeedData.Menus
            .Where(menu => menu.Type == "F" && !string.IsNullOrWhiteSpace(menu.Perms))
            .Select(menu => menu.Perms!)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>权限目录基线中的全部权限码（由 PermissionCatalogTests 从控制器元数据导出）</summary>
    private static HashSet<string> BaselinePermissions()
    {
        var baseline = OpenApiSurface.TryReadBaseline("permissions.baseline.json");
        Assert.True(baseline is not null, "缺少 permissions.baseline.json（先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests）");
        return (baseline!["codes"] as JsonArray ?? [])
            .Select(node => node!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>「AI 配置」目录下的菜单（搭建与接入）：菜单权限码 / 菜单名 / 组件路径</summary>
    public static TheoryData<string, string, string> AiConfigDirMenus => new()
    {
        { "ai:model:list", "AI 模型", "ai/model/index" },
        { "ai:prompt:query", "提示词资产", "ai/prompt/index" },
        { "ai:tool:list", "工具授权", "ai/tool/index" },
        { "ai:agent:query", "AI 智能体", "ai/agent/index" },
        { "ai:mcp:query", "MCP 服务", "ai/mcp-server/index" },
        { "ai:memory:query", "AI 记忆", "ai/memory/index" },
        { "ai:skill:list", "AI 技能", "ai/skill/index" }
    };

    /// <summary>「AI 运营」目录下的菜单（计量、成本、定时执行、观测与质量）：菜单权限码 / 菜单名 / 组件路径</summary>
    public static TheoryData<string, string, string> AiOpsDirMenus => new()
    {
        { "ai:usage:list", "用量分析", "ai/usage/index" },
        { "ai:quota:list", "额度管理", "ai/quota/index" },
        { "ai:auto-task:list", "AI 自动任务", "ai/auto-task/index" },
        { "ai:agent-run:list", "运行记录", "ai/run-records/index" },
        { "ai:eval:list", "回归评测", "ai/eval/index" }
    };

    /// <summary>「AI 知识库」一级目录下的子页：菜单权限码 / 菜单名 / 组件路径</summary>
    public static TheoryData<string, string, string> AiKnowledgeDirMenus => new()
    {
        { "ai:knowledge:list", "知识库", "ai-knowledge/library/index" },
        { "ai:knowledge:document:list", "文档与索引", "ai-knowledge/documents/index" },
        { "ai:knowledge:query", "召回测试", "ai-knowledge/retrieval/index" }
    };

    [Fact]
    public void 种子按钮权限码必须被控制器使用()
    {
        var used = BaselinePermissions();
        var orphan = SeededButtonPermissions().Where(code => !used.Contains(code)).OrderBy(code => code).ToList();

        Assert.True(orphan.Count == 0,
            "以下种子按钮权限码没有任何控制器动作使用（孤儿权限点）：\n  " + string.Join("\n  ", orphan));
    }

    [Theory]
    [MemberData(nameof(AiConfigDirMenus))]
    public void AI配置菜单必须挂在AI配置目录且可见_权限码与物理组件一致(string perms, string name, string component)
    {
        AssertAiMenu(InstallSeedData.AiDirId, perms, name, component);
    }

    [Theory]
    [MemberData(nameof(AiOpsDirMenus))]
    public void AI运营菜单必须挂在AI运营目录且可见_权限码与物理组件一致(string perms, string name, string component)
    {
        AssertAiMenu(InstallSeedData.AiOpsDirId, perms, name, component);
    }

    private static void AssertAiMenu(long parentId, string perms, string name, string component)
    {
        var menu = InstallSeedData.Menus.Single(item => item.Perms == perms && item.Type == "C");

        Assert.Equal(parentId, menu.ParentId);
        Assert.Equal(name, menu.Name);
        Assert.Equal(component, menu.Component);
        Assert.False(menu.Hidden);
    }

    [Theory]
    [MemberData(nameof(AiConfigDirMenus))]
    [MemberData(nameof(AiOpsDirMenus))]
    public void AI治理菜单权限码必须有对应按钮种子且被基线收录(string perms, string name, string component)
    {
        _ = name;
        _ = component;

        Assert.Contains(perms, SeededButtonPermissions());
        Assert.Contains(perms, BaselinePermissions());
    }

    [Theory]
    [MemberData(nameof(AiKnowledgeDirMenus))]
    public void AI知识库子页必须挂在一级目录下且可见_权限码与物理组件一致(string perms, string name, string component)
    {
        var menu = InstallSeedData.Menus.Single(item => item.Perms == perms && item.Type == "C");

        Assert.Equal(InstallSeedData.AiKnowledgeDir, menu.ParentId);
        Assert.Equal(name, menu.Name);
        Assert.Equal(component, menu.Component);
        Assert.False(menu.Hidden);
    }

    [Theory]
    [MemberData(nameof(AiKnowledgeDirMenus))]
    public void AI知识库子页权限码必须有对应按钮种子且被基线收录(string perms, string name, string component)
    {
        _ = name;
        _ = component;

        Assert.Contains(perms, SeededButtonPermissions());
        Assert.Contains(perms, BaselinePermissions());
    }

    [Fact]
    public void AI菜单不得残留在系统管理目录()
    {
        var stragglers = InstallSeedData.Menus
            .Where(menu => menu.ParentId == InstallSeedData.SystemDirId)
            .Where(menu => menu.Perms?.StartsWith("ai:", StringComparison.Ordinal) == true)
            .Select(menu => $"{menu.Name}({menu.Perms})")
            .ToList();

        Assert.True(stragglers.Count == 0,
            "以下 AI 菜单仍挂在「系统管理」目录，应迁至「AI 配置」/「AI 运营」：\n  " + string.Join("\n  ", stragglers));
    }

    [Fact]
    public void AI配置与运营一级目录路径排序与国际化键符合拆分方案()
    {
        var config = Assert.Single(InstallSeedData.Menus, menu => menu.Id == InstallSeedData.AiDirId);
        Assert.Equal("AI 配置", config.Name);
        Assert.Equal(0, config.ParentId);
        Assert.Equal("M", config.Type);
        Assert.Equal("ai", config.Path);
        Assert.Equal("menu.ai.root", config.I18nKey);
        Assert.False(config.Hidden);

        var ops = Assert.Single(InstallSeedData.Menus, menu => menu.Id == InstallSeedData.AiOpsDirId);
        Assert.Equal("AI 运营", ops.Name);
        Assert.Equal(0, ops.ParentId);
        Assert.Equal("M", ops.Type);
        Assert.Equal("ai-ops", ops.Path);
        Assert.Equal("menu.ai.ops.root", ops.I18nKey);
        Assert.False(ops.Hidden);
        Assert.True(ops.Order > config.Order);

        // 定稿顺序：AI知识库 → AI配置 → AI运营
        var knowledge = Assert.Single(InstallSeedData.Menus, menu => menu.Id == InstallSeedData.AiKnowledgeDir);
        Assert.True(knowledge.Order < config.Order);
        Assert.True(config.Order < ops.Order);
    }

    [Fact]
    public void AI配置与运营目录下全部菜单必须可见且子项数量符合预期()
    {
        var configChildren = InstallSeedData.Menus
            .Where(menu => menu.ParentId == InstallSeedData.AiDirId && menu.Type == "C" && !menu.Hidden)
            .ToList();
        var opsChildren = InstallSeedData.Menus
            .Where(menu => menu.ParentId == InstallSeedData.AiOpsDirId && menu.Type == "C" && !menu.Hidden)
            .ToList();

        // 拆分口径：AI 配置（搭建与接入）7 个子页，AI 运营（计量/成本/定时执行/观测/质量）5 个子页；知识库为独立一级目录。
        Assert.Equal(7, configChildren.Count);
        Assert.Equal(5, opsChildren.Count);
        Assert.All(configChildren, menu => Assert.False(menu.Hidden));
        Assert.All(opsChildren, menu => Assert.False(menu.Hidden));

        // 编辑智能体是隐藏路由标签页：挂在 AI 配置目录下、复用编辑权限、不进入侧栏。
        var editMenu = Assert.Single(InstallSeedData.Menus,
            menu => menu.Type == "C" && menu.Path == "agent-edit/index/:agentId");
        Assert.Equal(InstallSeedData.AiDirId, editMenu.ParentId);
        Assert.True(editMenu.Hidden);
        Assert.Equal("ai:agent:edit", editMenu.Perms);
        Assert.Equal("ai/agent/edit", editMenu.Component);
    }

    [Fact]
    public void AI智能体权限码必须全部有按钮种子()
    {
        var seeded = SeededButtonPermissions();

        foreach (var code in AgentPermissions)
        {
            Assert.Contains(code, seeded);
        }
    }

    [Fact]
    public void MCP服务权限码必须全部有按钮种子()
    {
        var seeded = SeededButtonPermissions();

        foreach (var code in McpPermissions)
        {
            Assert.Contains(code, seeded);
        }
    }

    /// <summary>
    /// 模板库按钮：种子必须有、基线必须收录，且列表/预览/套用三个动作只能使用该权限——
    /// 套用虽为 POST，但只是生成草稿载荷（写入仍走 ai:agent:add），不得借模板端点绕过智能体写权限。
    /// </summary>
    [Fact]
    public void 模板库权限码必须有按钮种子且三个模板动作同权()
    {
        var seeded = SeededButtonPermissions();
        foreach (var code in TemplatePermissions)
        {
            Assert.Contains(code, seeded);
            Assert.Contains(code, BaselinePermissions());
        }

        var baseline = OpenApiSurface.TryReadBaseline("permissions.baseline.json");
        Assert.True(baseline is not null, "缺少 permissions.baseline.json（先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests）");
        var actions = baseline!["actions"] as JsonObject ?? new JsonObject();
        string[] templateActions =
        [
            "AiAgentTemplateController.List",
            "AiAgentTemplateController.Preview",
            "AiAgentTemplateController.Apply"
        ];
        foreach (var action in templateActions)
        {
            var codes = actions[action] as JsonArray;
            Assert.True(codes is not null, $"权限基线缺少 {action}");
            Assert.Equal(TemplatePermissions, codes!.Select(node => node!.GetValue<string>()).ToArray());
        }
    }

    [Fact]
    public void AI用量权限码必须与模型配置权限码分离()
    {
        var baseline = OpenApiSurface.TryReadBaseline("permissions.baseline.json");
        Assert.True(baseline is not null, "缺少 permissions.baseline.json（先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests）");

        var actions = baseline!["actions"] as JsonObject ?? new JsonObject();
        var overview = actions["AiUsageController.Overview"] as JsonArray;

        Assert.NotNull(overview);
        Assert.Equal(UsageOverviewPermissions, overview!.Select(node => node!.GetValue<string>()).ToArray());
        Assert.Contains("ai:usage:list", BaselinePermissions());
    }

    /// <summary>
    /// 业务端/APP 知识库：入口菜单与「原文读取」必须成对存在，否则角色只授菜单时
    /// getRouters 会给出入口、原文读取却 403。目录浏览走 <c>ai:knowledge:apply</c>，
    /// 原文读取走 <c>ai:knowledge:read</c>，两者都必须挂在同一业务端菜单下、且该菜单对 APP 可见。
    /// 召回测试走详情查询码 <c>ai:knowledge:query</c>，与原文下载解耦。
    /// </summary>
    [Fact]
    public void 业务端知识库菜单必须成对下发原文读取按钮()
    {
        var menu = Assert.Single(InstallSeedData.Menus,
            item => item.Type == "C" && item.Perms == "ai:knowledge:apply");
        Assert.Equal(MenuSeed.BizDomain, menu.Domain);
        Assert.True(menu.Mobile, "业务端知识库菜单必须 Mobile=true，否则 APP getRouters 拿不到入口");

        var buttons = InstallSeedData.Menus
            .Where(item => item.ParentId == menu.Id && item.Type == "F")
            .Select(item => item.Perms)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("ai:knowledge:apply", buttons);
        Assert.Contains("ai:knowledge:read", buttons);

        // 按钮的域/移动端标记由 InstallSeedWriter.InheritButtonBoundary 从父菜单继承，
        // 这里只能断言父子关系；落库后的边界由 InstallSeedDomainScopeTests 覆盖。
        var baseline = OpenApiSurface.TryReadBaseline("permissions.baseline.json");
        Assert.True(baseline is not null, "缺少 permissions.baseline.json（先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests）");
        var actions = baseline!["actions"] as JsonObject ?? new JsonObject();
        string[] readActions = ["AiKnowledgeController.Content", "AiKnowledgeController.Chunks"];
        foreach (var action in readActions)
        {
            var codes = actions[action] as JsonArray;
            Assert.True(codes is not null, $"权限基线缺少 {action}");
            Assert.Equal(["ai:knowledge:read"], codes!.Select(node => node!.GetValue<string>()).ToArray());
        }

        // 召回测试只返回片段与分数，不返回原文，因此只要求详情查询码
        var previewCodes = actions["AiKnowledgeController.Preview"] as JsonArray;
        Assert.True(previewCodes is not null, "权限基线缺少 AiKnowledgeController.Preview");
        Assert.Equal(["ai:knowledge:query"], previewCodes!.Select(node => node!.GetValue<string>()).ToArray());
    }
}
