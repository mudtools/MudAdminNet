using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>菜单领域规则与路由构建测试（对应源 SysMenu 派生属性 + buildMenus）。</summary>
public class SysMenuDomainTests
{
    [Fact]
    public void 级目录路由应补斜杠且使用Layout组件()
    {
        var menu = SysMenu.Create("系统管理", SystemConstants.TopParentId, 1, SystemConstants.TypeDir, "system",
            null, null, SystemConstants.No, SystemConstants.Yes, "0", SystemConstants.Normal, null, "system", null,
            null, null);
        menu.MenuId = 100;

        Assert.Equal("System", menu.RouteName);
        Assert.Equal("/system", menu.RouterPath);
        Assert.Equal(SystemConstants.Layout, menu.ComponentInfo);
    }

    [Fact]
    public void 一级菜单应为内部跳转()
    {
        var menu = SysMenu.Create("用户管理", SystemConstants.TopParentId, 1, SystemConstants.TypeMenu, "user",
            "system/user/index", null, SystemConstants.No, SystemConstants.Yes, "0", SystemConstants.Normal,
            "system:user:list", "user", null, null, null);
        menu.MenuId = 101;

        Assert.True(menu.IsMenuFrame);
        Assert.Equal(string.Empty, menu.RouteName);
        Assert.Equal("/", menu.RouterPath);
        // 源 getComponentInfo：一级菜单内部跳转外层固定 Layout，页面组件下放到 children
        Assert.Equal(SystemConstants.Layout, menu.ComponentInfo);

        var routers = SysMenuPresentation.BuildRouters([menu]);
        var root = Assert.Single(routers);
        Assert.Null(root.Meta);
        var child = Assert.Single(root.Children!);
        Assert.Equal("User101", child.Name);
    }

    [Fact]
    public void 路由祖先闭包应补齐目录且不重复()
    {
        var parentById = new Dictionary<long, long> { [3] = 2, [2] = 1, [1] = 0 };
        var containers = new HashSet<long> { 1, 2 };

        var expanded = SysMenuPresentation.ExpandWithAncestors([3, 2], parentById, containers);

        Assert.Equal(new long[] { 3, 2, 1 }, expanded);
        Assert.Equal(expanded.Count, expanded.Distinct().Count());
    }

    [Fact]
    public void 路由祖先闭包遇到断链或非目录应停止()
    {
        var parentById = new Dictionary<long, long> { [3] = 2, [2] = 99 };
        var containers = new HashSet<long> { 2 };

        var expanded = SysMenuPresentation.ExpandWithAncestors([3], parentById, containers);

        Assert.Equal(new long[] { 3, 2 }, expanded);
    }

    [Fact]
    public void 路由祖先闭包应限制深度()
    {
        var parentById = Enumerable.Range(1, 40).ToDictionary(id => (long)id, id => (long)id - 1);
        var containers = Enumerable.Range(1, 40).Select(id => (long)id).ToHashSet();

        var expanded = SysMenuPresentation.ExpandWithAncestors([40], parentById, containers, maxDepth: 3);

        Assert.Equal(new long[] { 40, 39, 38, 37 }, expanded);
    }

    [Fact]
    public void 内链地址应替换域名特殊字符()
    {
        Assert.Equal("mudadmin/vip/", SysMenu.InnerLinkReplaceEach("http://www.mudadmin.vip/"));
        Assert.True(SysMenu.IsHttp("https://mudadmin.vip"));
        Assert.False(SysMenu.IsHttp("system/user"));
    }

    [Fact]
    public void 菜单名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysMenu.Create(null, 0, 1, SystemConstants.TypeDir, null, null,
            null, null, null, null, null, null, null, null, null, null));

        var tooLong = new string('菜', SysMenu.MaxMenuNameLength + 1);
        Assert.Throws<DomainException>(() => SysMenu.Create(tooLong, 0, 1, SystemConstants.TypeDir, null, null,
            null, null, null, null, null, null, null, null, null, null));
    }

    [Fact]
    public async Task 新增菜单路由冲突应拒绝()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        var reader = Substitute.For<ISysMenuReader>();
        reader.GetRouteCandidatesAsync(Arg.Any<CancellationToken>())
            .Returns([new SysMenuRouteCandidate(9, 0, "system", SystemConstants.TypeDir, SystemConstants.No, "系统管理")]);

        var handler = new AddSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysMenuCommand(new SysMenuBo
            {
                ParentId = 0,
                MenuName = "系统管理2",
                MenuType = SystemConstants.TypeDir,
                Path = "system",
                OrderNum = 2
            }), CancellationToken.None));

        Assert.Equal("新增菜单'系统管理2'失败，路由名称或地址已存在", ex.Message);
    }

    [Fact]
    public async Task 新增外链菜单地址非法应拒绝()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        var reader = Substitute.For<ISysMenuReader>();

        var handler = new AddSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysMenuCommand(new SysMenuBo
            {
                ParentId = 0,
                MenuName = "外链",
                MenuType = SystemConstants.TypeMenu,
                Path = "mudadmin.vip",
                IsFrame = SystemConstants.Yes,
                OrderNum = 3
            }), CancellationToken.None));

        Assert.Equal("新增菜单'外链'失败，地址必须以http(s)://开头", ex.Message);
    }

    [Fact]
    public async Task 删除存在子菜单应返回警告码()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        var reader = Substitute.For<ISysMenuReader>();
        reader.CountChildrenAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysMenuCommand(100), CancellationToken.None));

        Assert.Equal("存在子菜单,不允许删除", ex.Message);
        Assert.Equal(601, ex.Code);
    }
}
