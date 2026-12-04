using System.Reflection;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Modules.DocumentLibrary.Controllers;
using MudAdmin.Modules.DocumentLibrary.Install;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>
/// 文档中心安装种子：主键必须落在模块自己登记的段内，且业务端菜单必须声明页面实际调用的按钮权限
/// （会话权限按客户端域过滤，业务域没有按钮就只剩 document:list，页面动作全部 403「没有访问权限」）。
/// </summary>
public sealed class DocumentLibraryInstallSeedContributorTests
{
    private static DocumentLibraryInstallSeedContributor Create() => new(TimeProvider.System);

    [Fact]
    public void 声明数据_应通过种子校验且不再提示段未登记()
    {
        var contributor = Create();

        var result = InstallSeedValidator.Validate(
            [new SeedBundle(contributor.ModuleName, contributor.GetSeedData(), contributor.IdRange)]);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 声明数据_菜单主键应全部落在登记段内()
    {
        var contributor = Create();
        var range = contributor.IdRange;

        Assert.NotNull(range);
        Assert.All(contributor.GetSeedData().Menus,
            menu => Assert.InRange(menu.Id, range!.MenuFrom, range.MenuTo - 1));
    }

    /// <summary>
    /// 业务端页面会调用上传/编辑/删除/预览/下载/分享/恢复/彻底删除，缺任一按钮权限码就会 403。
    /// 按钮自身声明域为默认 admin，实际域由父菜单继承（InstallSeedWriter.InheritButtonBoundary），故按父菜单判定业务域。
    /// </summary>
    [Fact]
    public void 业务端菜单应声明页面实际调用的按钮权限()
    {
        var menus = Create().GetSeedData().Menus;
        var bizMenuIds = menus
            .Where(menu => menu.Type != "F" && string.Equals(menu.Domain, MenuSeed.BizDomain, StringComparison.Ordinal))
            .Select(menu => menu.Id)
            .ToHashSet();
        var bizButtonPerms = menus
            .Where(menu => menu.Type == "F" && bizMenuIds.Contains(menu.ParentId))
            .Select(menu => menu.Perms)
            .Where(perms => !string.IsNullOrEmpty(perms))
            .ToHashSet();

        string[] required =
        [
            "document:document:upload", "document:document:edit", "document:document:remove",
            "document:document:preview", "document:document:download", "document:document:share",
            "document:recycle:restore", "document:recycle:purge"
        ];
        Assert.All(required, perms => Assert.Contains(perms, bizButtonPerms));
    }

    /// <summary>分类树是业务端列表筛选与上传选择的只读数据，只持有 document:list 的业务角色也应能读。</summary>
    [Fact]
    public void 分类树读取应允许文档查看权限()
    {
        var attribute = typeof(DocumentController)
            .GetMethod(nameof(DocumentController.CategoryTree))!
            .GetCustomAttribute<RequirePermissionAttribute>();

        Assert.NotNull(attribute);
        Assert.Contains("document:list", attribute.Permissions);
        Assert.Contains("document:category:list", attribute.Permissions);
    }
}
