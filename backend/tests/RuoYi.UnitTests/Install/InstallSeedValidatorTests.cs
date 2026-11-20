using RuoYi.Infrastructure.Install;

namespace RuoYi.UnitTests.Install;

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
            menu => menu.Id is 1761400000000011616L or 1761400000000011618L);
    }

    [Fact]
    public void 核心种子_包含任务调度菜单与四个权限点()
    {
        var menu = InstallSeedData.Menus.Single(m => m.Id == 1761400000000018000L);
        Assert.Equal("monitor:job:list", menu.Perms);

        var buttonPerms = InstallSeedData.Menus
            .Where(m => m.ParentId == menu.Id)
            .Select(m => m.Perms)
            .ToHashSet();
        Assert.Equal(
            new HashSet<string?>
            {
                "monitor:job:list", "monitor:job:trigger", "monitor:job:pause", "monitor:job:resume"
            },
            buttonPerms);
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
