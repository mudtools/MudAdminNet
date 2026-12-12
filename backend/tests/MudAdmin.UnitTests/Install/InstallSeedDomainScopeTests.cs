using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 三入口客户端与业务应用权限种子：入口域/设备/超时必须与方案一致，
/// 业务应用治理入口与发布权限按钮必须落库。
/// </summary>
public sealed class InstallSeedDomainScopeTests
{
    [Fact]
    public void 三入口客户端按域与设备隔离且超时递增()
    {
        var clients = InstallSeedData.Clients;
        Assert.Equal(3, clients.Count);

        var admin = Assert.Single(clients, client => client.ClientKey == "admin");
        Assert.Equal("admin", admin.Domain);
        Assert.Equal("pc", admin.DeviceType);
        Assert.Equal("/**", admin.AccessPath);
        Assert.Equal((1800, 28800), (admin.ActiveTimeout, admin.Timeout));
        Assert.Null(admin.MinClientVersion);

        var biz = Assert.Single(clients, client => client.ClientKey == "biz");
        Assert.Equal("biz", biz.Domain);
        Assert.Equal("pc", biz.DeviceType);
        Assert.Equal((7200, 604800), (biz.ActiveTimeout, biz.Timeout));
        Assert.Equal("password", biz.GrantType);
        Assert.Contains("/system/business-app/my", biz.AccessPath);
        Assert.DoesNotContain("/system/business-app/**", biz.AccessPath);
        Assert.DoesNotContain("/workflow/**", biz.AccessPath);
        Assert.Contains("/system/menu/getRouters", biz.AccessPath);
        Assert.Contains("/workflow/leave/**", biz.AccessPath);
        Assert.Contains("/workflow/designer/user-options", biz.AccessPath);

        var app = Assert.Single(clients, client => client.ClientKey == "app");
        Assert.Equal("biz", app.Domain);
        Assert.Equal("app", app.DeviceType);
        Assert.Equal((604800, 2592000), (app.ActiveTimeout, app.Timeout));
        Assert.Equal("1.0.0", app.MinClientVersion);
        Assert.Contains("/system/business-app/my", app.AccessPath);
        Assert.DoesNotContain("/system/business-app/**", app.AccessPath);
        // APP 首页入口目录由 getRouters（deviceType=app 剪枝）驱动
        Assert.Contains("/system/menu/getRouters", app.AccessPath);
        Assert.DoesNotContain("/workflow/leave", app.AccessPath);
    }

    [Fact]
    public void 业务端只开放已确认的个人与工作流路径()
    {
        var biz = Assert.Single(InstallSeedData.Clients, client => client.ClientKey == "biz");
        string[] allowedRules =
        [
            "/workflow/task/pageByTaskWait", "/workflow/task/getTask/*", "/workflow/task/mobile/**",
            "/workflow/task/startContext/*", "/workflow/task/startWorkFlow",
            "/workflow/form/upload", "/workflow/task/taskOperation/transferTask",
            "/workflow/task/taskOperation/addSignature", "/workflow/task/taskOperation/reductionSignature",
            "/workflow/task/claimTask/*", "/workflow/task/ccRead/*",
            "/workflow/instance/pageByCurrent", "/workflow/instance/getInfo/*",
            "/workflow/designer/execute/load/*", "/workflow/designer/execute/hisLoad/*",
            "/workflow/designer/execute/instance/*", "/workflow/designer/execute/handle",
            "/workflow/leave/**", "/resource/message/**", "/monitor/online/myself/**"
        ];
        Assert.All(allowedRules, rule => Assert.Contains(rule, biz.AccessPath, StringComparison.Ordinal));

        Assert.DoesNotContain("/resource/**", biz.AccessPath);
        Assert.DoesNotContain("/system/user/list", biz.AccessPath);
        Assert.DoesNotContain("/workflow/definition/**", biz.AccessPath);
    }

    [Fact]
    public void 内置客户端访问路径必须落在映射容量内()
    {
        Assert.All(InstallSeedData.Clients,
            client => Assert.True(client.AccessPath.Length <= SysClient.MaxAccessPathLength,
                $"{client.ClientKey}: {client.AccessPath.Length}"));
    }

    [Fact]
    public void 业务应用入口与发布权限按钮已声明()
    {
        var appMenu = Assert.Single(InstallSeedData.Menus,
            menu => menu.Perms == "system:business-app:list");
        Assert.Equal("business-app", appMenu.Path);
        Assert.Equal("system/business-app/index", appMenu.Component);
        Assert.Equal(MenuSeed.AdminDomain, appMenu.Domain);
        Assert.False(appMenu.Mobile);

        var buttons = InstallSeedData.Menus
            .Where(menu => menu.ParentId == appMenu.Id && menu.Type == "F")
            .Select(menu => menu.Perms)
            .ToHashSet();
        string?[] expected =
        [
            "system:business-app:query",
            "system:business-app:add",
            "system:business-app:edit",
            "system:business-app:remove",
            "system:business-app:publish"
        ];
        Assert.All(expected, perm => Assert.Contains(perm, buttons));
    }
}
