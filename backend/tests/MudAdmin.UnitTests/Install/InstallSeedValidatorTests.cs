using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.UnitTests.Install;

/// <summary>安装种子校验：核心种子完整性与冲突检测。</summary>
public sealed class InstallSeedValidatorTests
{
    private static SeedBundle CoreBundle() => new("Core", new ModuleSeedData(
        InstallSeedData.Menus,
        InstallSeedData.DictTypes,
        InstallSeedData.DictData,
        InstallSeedData.Configs,
        []));

    [Fact]
    public void 核心种子_主键唯一且父级完整()
    {
        var result = InstallSeedValidator.Validate([CoreBundle()]);

        Assert.Empty(result.Errors);
    }

    [Fact]
    public void 核心种子_不再包含工作流数据()
    {
        Assert.DoesNotContain(InstallSeedData.Menus,
            menu => menu.Perms?.StartsWith("workflow:", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(InstallSeedData.DictTypes,
            dictType => dictType.Type.StartsWith("wf_", StringComparison.Ordinal));
        Assert.DoesNotContain(InstallSeedData.Menus,
            menu => menu.Id is 1761400000000022116L or 1761400000000022118L);
    }

    [Fact]
    public void 核心种子_调度中心为一级目录且下挂四个独立页面与全部按钮权限点()
    {
        var dir = InstallSeedData.Menus.Single(m => m.Id == InstallSeedData.SchedulerDirId);
        Assert.Equal(0, dir.ParentId);
        Assert.Equal("调度中心", dir.Name);
        Assert.Equal("M", dir.Type);
        Assert.Equal("scheduler", dir.Path);
        Assert.Null(dir.Component);
        Assert.Null(dir.Perms);

        var menus = InstallSeedData.Menus
            .Where(m => m.ParentId == dir.Id && m.Type == "C")
            .OrderBy(m => m.Order)
            .ToList();
        Assert.Equal(
            new (string Name, string Path, string Component, string Perms)[]
            {
                ("运行概览", "overview", "monitor/scheduler/overview/index", "monitor:job:list"),
                ("调度任务", "jobs", "monitor/scheduler/jobs/index", "monitor:job:list"),
                ("执行历史", "logs", "monitor/scheduler/logs/index", "monitor:jobLog:list"),
                ("调度实例", "instances", "monitor/scheduler/instances/index", "monitor:job:list")
            },
            menus.Select(m => (m.Name, m.Path!, m.Component!, m.Perms!)).ToArray());

        var jobsMenu = menus.Single(m => m.Path == "jobs");
        var logsMenu = menus.Single(m => m.Path == "logs");
        Assert.Equal(
            new HashSet<string?>
            {
                "monitor:job:list", "monitor:job:trigger", "monitor:job:pause", "monitor:job:resume",
                "monitor:job:add", "monitor:job:edit", "monitor:job:remove"
            },
            InstallSeedData.Menus.Where(m => m.ParentId == jobsMenu.Id).Select(m => m.Perms).ToHashSet());
        Assert.Equal(
            new HashSet<string?>
            {
                "monitor:jobLog:list", "monitor:jobLog:remove", "monitor:jobLog:export"
            },
            InstallSeedData.Menus.Where(m => m.ParentId == logsMenu.Id).Select(m => m.Perms).ToHashSet());
    }

    [Fact]
    public void 核心种子_包含AI对话菜单且不残留死链菜单()
    {
        var assistant = InstallSeedData.Menus.Single(m => m.Id == 1761400000000000004L);
        Assert.Equal("AI 对话", assistant.Name);
        Assert.Equal("ai:chat:use", assistant.Perms);
        Assert.Equal("ai/assistant/index", assistant.Component);
        Assert.Equal(MenuSeed.AdminDomain, assistant.Domain);

        Assert.DoesNotContain(InstallSeedData.Menus, menu => menu.Id is 1761400000000000120L or 1761400000000000121L);
        Assert.DoesNotContain(InstallSeedData.Menus,
            menu => menu.Perms is "monitor:snailjob:list" or "monitor:snailai:list");
    }

    [Fact]
    public void 核心种子_业务域存在AI对话入口且与管理域同权限码()
    {
        var biz = InstallSeedData.Menus.Single(
            menu => menu.Type == "C" && menu.Perms == "ai:chat:use" && menu.Domain == MenuSeed.BizDomain);

        Assert.Equal(0, biz.ParentId);
        Assert.Equal("ai/dialog/index", biz.Component);
        Assert.False(biz.Hidden);
        // APP 页面已发布（views/ai/AiChatView.vue + entries.ts 映射）：mobile 必须为 true 才有宫格入口。
        // 反向约束：若再次回退 APP 页面，必须同步改回 false，否则首页出现死入口。
        Assert.True(biz.Mobile);
    }

    [Fact]
    public void 客户端种子_业务端与APP必须放行AI对话路径()
    {
        static string[] Paths(string accessPath)
            => accessPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var client in InstallSeedData.Clients.Where(c => c.Domain == "biz"))
        {
            var paths = Paths(client.AccessPath);
            Assert.Contains("/ai/chat", paths);
            Assert.Contains("/ai/chat/**", paths);
            Assert.Contains("/ai/config", paths);
            Assert.Contains("/ai/session/**", paths);
            Assert.Contains("/ai/attachment", paths);
            Assert.Contains("/ai/quota/my", paths);
            Assert.Contains("/ai/tool/action/**", paths);
            // 治理端点在客户端路径层也不放行（纵深防御）
            Assert.DoesNotContain("/ai/**", paths);
            Assert.DoesNotContain("/ai/quota/**", paths);
        }
    }

    [Fact]
    public void 客户端种子_APP必须放行字典数据读取路径且不放行字典治理路径()
    {
        var app = InstallSeedData.Clients.Single(client => client.ClientKey == "app");
        var paths = app.AccessPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Contains("/system/dict/data/type/**", paths);
        Assert.Contains("/system/dict/data/types", paths);
        Assert.Contains("/system/dict/data/version", paths);
        Assert.DoesNotContain("/system/dict/**", paths);
    }

    [Fact]
    public void 校验_重复菜单主键与缺失父级应报错()
    {
        var orphan = new MenuSeed(1, 99, "孤儿菜单", 1, "M", "a", null, null, "#");
        var first = new SeedBundle("Demo", new ModuleSeedData([orphan], [], [], [], []));
        var second = new SeedBundle("DemoExtra", new ModuleSeedData([orphan], [], [], [], []));

        var result = InstallSeedValidator.Validate([first, second]);

        Assert.Contains(result.Errors, error => error.Contains("重复"));
        Assert.Contains(result.Errors, error => error.Contains("父级 99"));
    }

    [Fact]
    public void 校验_模块使用核心ID段应报错并提示段未登记()
    {
        var menu = new MenuSeed(1, 0, "占用核心段", 1, "C", "bad", "bad/index", "bad:list", "#");
        var bundle = new SeedBundle("Demo", new ModuleSeedData([menu], [], [], [], []));

        var result = InstallSeedValidator.Validate([bundle]);

        Assert.Contains(result.Errors, error => error.Contains("不在分配段"));
        Assert.Contains(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 校验_模块显式声明ID段后使用声明段且不再告警未登记()
    {
        var menu = new MenuSeed(1761400000000022000L, 0, "工作流", 1, "M", "workflow", null, null, "#");
        var dictType = new DictTypeSeed(InstallSeedIdRanges.ModuleDictStart + 1000L, "流程状态", "wf_status");
        var dictData = new DictDataSeed(InstallSeedIdRanges.ModuleDictStart + 1100L, "wf_status", "草稿", "draft", 1);
        var bundle = new SeedBundle("Workflow", new ModuleSeedData([menu], [dictType], [dictData], [], []),
            new SeedIdRange(1761400000000022000L, 1761400000000023000L,
                InstallSeedIdRanges.ModuleDictStart + 1000L, InstallSeedIdRanges.ModuleDictStart + 2000L));

        var result = InstallSeedValidator.Validate([bundle]);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 校验_未声明ID段的模块字典与参数越界应报错()
    {
        var dictType = new DictTypeSeed(2100, "越界字典", "demo_dict");
        var dictData = new DictDataSeed(2101, "demo_dict", "正常", "1", 1);
        var config = new ConfigSeed(20, "越界参数", "demo.config", "1");
        var bundle = new SeedBundle("Demo", new ModuleSeedData([], [dictType], [dictData], [config], []));

        var result = InstallSeedValidator.Validate([bundle]);

        Assert.Contains(result.Errors, error => error.Contains("字典类型 demo_dict") && error.Contains("不在分配段"));
        Assert.Contains(result.Errors, error => error.Contains("字典数据") && error.Contains("不在分配段"));
        Assert.Contains(result.Errors, error => error.Contains("参数 demo.config") && error.Contains("不在分配段"));
        Assert.Contains(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 校验_核心种子使用公共目录常量作为模块菜单父级()
    {
        var child = new MenuSeed(1761400000000020000L, InstallSeedCatalog.MonitorDirMenuId, "演示页", 1, "C",
            "demo", "demo/index", "demo:list", "#");
        var bundle = new SeedBundle("Demo", new ModuleSeedData([child], [], [], [], []));

        var result = InstallSeedValidator.Validate([CoreBundle(), bundle]);

        Assert.Empty(result.Errors);
    }

    [Fact]
    public void 校验_跨模块复用权限码应告警()
    {
        var coreMenu = new MenuSeed(1761400000000000110L, 0, "核心入口", 1, "C", "shared", "shared/index", "demo:shared", "#");
        var moduleMenu = new MenuSeed(1761400000000020000L, 0, "模块入口", 1, "C", "shared", "shared/index", "demo:shared", "#");
        var core = new SeedBundle("Core", new ModuleSeedData([coreMenu], [], [], [], []));
        var module = new SeedBundle("Demo", new ModuleSeedData([moduleMenu], [], [], [], []));

        var result = InstallSeedValidator.Validate([core, module]);

        Assert.Empty(result.Errors);
        Assert.Contains(result.Warnings, warning => warning.Contains("demo:shared") && warning.Contains("多个模块"));
    }

    [Fact]
    public void 校验_字典参数冲突与自助菜单缺失应报错()
    {
        var dictA = new DictTypeSeed(10, "状态A", "demo_status");
        var dictB = new DictTypeSeed(11, "状态B", "demo_status");
        var dictData = new DictDataSeed(12, "demo_status", "正常", "1", 1);
        var configA = new ConfigSeed(20, "参数", "demo.key", "1");
        var configB = new ConfigSeed(21, "参数副本", "demo.key", "2");
        var first = new SeedBundle("A", new ModuleSeedData([], [dictA], [dictData], [configA], [999]));
        var second = new SeedBundle("B", new ModuleSeedData([], [dictB], [dictData], [configB], []));

        var result = InstallSeedValidator.Validate([first, second]);

        Assert.Contains(result.Errors, error => error.Contains("字典类型 demo_status"));
        Assert.Contains(result.Errors, error => error.Contains("值 1"));
        Assert.Contains(result.Errors, error => error.Contains("参数键 demo.key"));
        Assert.Contains(result.Errors, error => error.Contains("自助菜单 999"));
    }
}
