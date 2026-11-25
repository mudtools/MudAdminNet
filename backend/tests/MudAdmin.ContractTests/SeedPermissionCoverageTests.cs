using System.Text.Json.Nodes;

using MudAdmin.Infrastructure.Install;

namespace MudAdmin.ContractTests;

/// <summary>
/// 核心种子权限一致性门禁（docs/ai-config-remediation-plan.md §11.1 / N5）：
/// <list type="bullet">
/// <item>种子里的按钮权限码必须被某个控制器动作使用（否则是孤儿权限点，永远授了也没用）；</item>
/// <item>反过来，AI 模型管理的权限码必须有对应按钮种子（否则超管之外无法授权）。</item>
/// </list>
/// 说明：<c>SeedPermissionCoverageTests</c> 在 <c>MudAdmin.Modules.Workflow.Tests</c> 只覆盖 workflow 模块，
/// 核心段（含本次新增的 <c>ai:model:*</c>）此前没有任何门禁，故在此补齐。
/// </summary>
public sealed class SeedPermissionCoverageTests
{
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

    [Fact]
    public void 种子按钮权限码必须被控制器使用()
    {
        var used = BaselinePermissions();
        var orphan = SeededButtonPermissions().Where(code => !used.Contains(code)).OrderBy(code => code).ToList();

        Assert.True(orphan.Count == 0,
            "以下种子按钮权限码没有任何控制器动作使用（孤儿权限点）：\n  " + string.Join("\n  ", orphan));
    }

    [Fact]
    public void AI模型权限点必须有对应按钮种子()
    {
        var seeded = SeededButtonPermissions();

        foreach (var code in new[] { "ai:model:list", "ai:model:add", "ai:model:edit", "ai:model:remove" })
        {
            Assert.Contains(code, seeded);
        }
    }

    [Fact]
    public void AI模型菜单应挂在系统目录且为隐藏入口()
    {
        var menu = InstallSeedData.Menus.Single(item => item.Perms == "ai:model:list" && item.Type == "C");

        Assert.Equal(InstallSeedData.SystemDirId, menu.ParentId);
        Assert.Equal("system/ai-model/index", menu.Component);
        Assert.True(menu.Hidden);
    }

    [Fact]
    public void AI工具授权权限点必须有对应按钮种子且菜单隐藏()
    {
        var seeded = SeededButtonPermissions();
        Assert.Contains("ai:tool:list", seeded);
        Assert.Contains("ai:tool:edit", seeded);

        var menu = InstallSeedData.Menus.Single(item => item.Perms == "ai:tool:list" && item.Type == "C");
        Assert.Equal(InstallSeedData.SystemDirId, menu.ParentId);
        Assert.Equal("system/ai-tool/index", menu.Component);
        Assert.True(menu.Hidden);
    }
}
