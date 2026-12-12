using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Menu;

/// <summary>
/// 动态路由按客户端域分流：管理端只拿管理域，业务端只拿业务域，
/// 且业务域中挂在应用下的菜单仅在应用已发布时出现。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysMenuRouterDomainTests : IDisposable
{
    private const long AdminRootId = 1L;
    private const long AdminLeafId = 2L;
    private const long BizRootId = 10L;
    private const long BizCommonLeafId = 11L;
    private const long BizAppLeafId = 12L;
    private const long BizMobileLeafId = 13L;
    private const long BizMobileGroupId = 14L;
    private const long BizMobileDetailId = 15L;
    private const long BizEmptyDirId = 16L;
    private const long BizDisabledDirId = 17L;
    private const long BizDisabledMobileLeafId = 18L;
    private const long BusinessAppId = 999L;
    private const long UserId = 100L;
    private const long RoleId = 3L;
    private static readonly string[] BizPortalRootPaths = ["profile", "contract", "mobile-todo", "mobile-process", "empty"];
    private static readonly string[] BizPortalOfflineRootPaths = ["profile", "mobile-todo", "mobile-process", "empty"];
    private static readonly string[] AppPortalRootPaths = ["mobile-todo", "mobile-process"];

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-router-domain-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public SysMenuRouterDomainTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysBusinessApp), typeof(SysBusinessAppScope),
            typeof(SysUser), typeof(SysUserRole), typeof(SysRole), typeof(SysRoleMenu), typeof(SysDept));
        AuditAop.Register(_fsql, TimeProvider.System);

        _fsql.Insert(new[]
        {
            Menu(AdminRootId, SystemConstants.TopParentId, "系统管理", "system", SystemConstants.TypeDir,
                SysMenuDomains.Admin),
            Menu(AdminLeafId, AdminRootId, "用户管理", "user", SystemConstants.TypeMenu, SysMenuDomains.Admin),
            Menu(BizRootId, SystemConstants.TopParentId, "业务门户", "portal", SystemConstants.TypeDir, SysMenuDomains.Biz),
            Menu(BizCommonLeafId, BizRootId, "个人中心", "profile", SystemConstants.TypeMenu, SysMenuDomains.Biz),
            Menu(BizAppLeafId, BizRootId, "合同管理", "contract", SystemConstants.TypeMenu, SysMenuDomains.Biz,
                BusinessAppId),
            Menu(BizMobileLeafId, BizRootId, "移动待办", "mobile-todo", SystemConstants.TypeMenu,
                SysMenuDomains.Biz, mobile: true),
            Menu(BizMobileGroupId, BizRootId, "移动流程", "mobile-process", SystemConstants.TypeDir,
                SysMenuDomains.Biz),
            Menu(BizMobileDetailId, BizMobileGroupId, "移动流程详情", "mobile-detail", SystemConstants.TypeMenu,
                SysMenuDomains.Biz, mobile: true),
            Menu(BizEmptyDirId, BizRootId, "空目录", "empty", SystemConstants.TypeDir, SysMenuDomains.Biz),
            Menu(BizDisabledDirId, BizRootId, "停用目录", "disabled", SystemConstants.TypeDir,
                SysMenuDomains.Biz, status: SystemConstants.Disable),
            Menu(BizDisabledMobileLeafId, BizDisabledDirId, "停用移动菜单", "disabled-mobile",
                SystemConstants.TypeMenu, SysMenuDomains.Biz, status: SystemConstants.Disable, mobile: true)
        }).ExecuteAffrows();
        _fsql.Insert(new SysBusinessApp
        {
            Id = BusinessAppId,
            Code = "contract-portal",
            Name = "合同门户",
            OwnerUserId = UserId,
            Status = SysBusinessAppStatuses.Published,
            Version = 1,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrows();
        _fsql.Insert(new SysBusinessAppScope
        {
            BusinessAppId = BusinessAppId,
            ScopeType = SysBusinessAppScopeTypes.All,
            ScopeId = 0
        }).ExecuteAffrows();
    }

    private static SysMenu Menu(long id, long parentId, string name, string path, string type, string domain,
        long? businessAppId = null, bool mobile = false, string status = SystemConstants.Normal) => new()
    {
        MenuId = id,
        ParentId = parentId,
        MenuName = name,
        OrderNum = (int)id,
        MenuType = type,
        Path = path,
        Component = type == SystemConstants.TypeMenu ? $"{path}/index" : null,
        IsFrame = SystemConstants.No,
        IsCache = SystemConstants.No,
        Visible = "0",
        Status = status,
        Icon = "#",
        Domain = domain,
        BusinessAppId = businessAppId,
        Mobile = mobile,
        CreateDept = 0,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = DateTime.UtcNow
    };

    private GetRoutersQueryHandler Handler(string? clientId, string domain, bool registered = true,
        bool enabled = true, string deviceType = "pc")
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        currentUser.UserId.Returns(UserId);
        currentUser.ClientId.Returns(clientId);

        var policyReader = Substitute.For<IClientPolicyReader>();
        if (registered)
        {
            var id = clientId ?? string.Empty;
            policyReader.GetAsync(id, Arg.Any<CancellationToken>())
                .Returns(new ClientPolicy(id, enabled, ["/**"], []) { Domain = domain, DeviceType = deviceType });
        }
        return new GetRoutersQueryHandler(_fsql, currentUser, policyReader);
    }

    [Fact]
    public async Task 管理端路由只包含管理域菜单()
    {
        var routers = await Handler("mud-admin-2026", SysMenuDomains.Admin)
            .Handle(new GetRoutersQuery(), CancellationToken.None);

        var root = Assert.Single(routers);
        Assert.Equal("/system", root.Path);
        Assert.Equal("user", Assert.Single(root.Children!).Path);
    }

    [Fact]
    public async Task 业务端路由只包含业务域且应用菜单随发布状态增删()
    {
        var handler = Handler("mud-biz-2026", SysMenuDomains.Biz);

        var routers = await handler.Handle(new GetRoutersQuery(), CancellationToken.None);
        var root = Assert.Single(routers);
        Assert.Equal("/portal", root.Path);
        Assert.Equal(BizPortalRootPaths,
            root.Children!.Select(child => child.Path).ToArray());

        await _fsql.Update<SysBusinessApp>()
            .Set(a => a.Status, SysBusinessAppStatuses.Offline)
            .Where(a => a.Id == BusinessAppId)
            .ExecuteAffrowsAsync();

        var afterOffline = await handler.Handle(new GetRoutersQuery(), CancellationToken.None);
        var offlineRoot = Assert.Single(afterOffline);
        Assert.Equal(BizPortalOfflineRootPaths,
            offlineRoot.Children!.Select(child => child.Path).ToArray());
    }

    [Fact]
    public async Task APP路由只保留Mobile菜单与所需目录且剪除空目录()
    {
        var routers = await Handler("mud-app-2026", SysMenuDomains.Biz, deviceType: "app")
            .Handle(new GetRoutersQuery(), CancellationToken.None);

        var root = Assert.Single(routers);
        Assert.Equal("/portal", root.Path);
        Assert.Equal(AppPortalRootPaths,
            root.Children!.Select(child => child.Path).ToArray());
        var group = root.Children![1];
        Assert.Equal("mobile-detail", Assert.Single(group.Children!).Path);
    }

    [Fact]
    public async Task APP没有Mobile入口时不得返回纯目录树()
    {
        await _fsql.Delete<SysMenu>().Where(a => a.Mobile).ExecuteAffrowsAsync();

        var routers = await Handler("mud-app-2026", SysMenuDomains.Biz, deviceType: "app")
            .Handle(new GetRoutersQuery(), CancellationToken.None);

        Assert.Empty(routers);
    }

    [Fact]
    public async Task APP入口必须同时具备Mobile菜单完整目录链与应用可见性()
    {
        var reader = new EntryAccessReader(_fsql);
        Assert.True(await reader.CanEnterAsync(UserId, true, SysMenuDomains.Biz, "app", CancellationToken.None));

        await _fsql.Update<SysMenu>()
            .Set(a => a.Mobile, false)
            .Where(a => a.Mobile)
            .ExecuteAffrowsAsync();
        Assert.False(await reader.CanEnterAsync(UserId, true, SysMenuDomains.Biz, "app", CancellationToken.None));

        await _fsql.Update<SysMenu>()
            .Set(a => a.Mobile, true)
            .Where(a => a.MenuId == BizRootId || a.MenuId == BizMobileGroupId
                        || a.MenuId == BizMobileLeafId || a.MenuId == BizMobileDetailId)
            .ExecuteAffrowsAsync();
        await _fsql.Delete<SysMenu>().Where(a => a.MenuId == BizRootId).ExecuteAffrowsAsync();
        Assert.False(await reader.CanEnterAsync(UserId, true, SysMenuDomains.Biz, "app", CancellationToken.None));
    }

    [Fact]
    public async Task 业务端菜单祖先闭包不得借用其他域的目录()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(false);
        currentUser.UserId.Returns(UserId);
        currentUser.ClientId.Returns("mud-biz-2026");
        await _fsql.Insert(new SysRole
        {
            RoleId = RoleId,
            RoleName = "业务用户",
            RoleKey = "biz-user",
            RoleSort = 1,
            DataScope = "1",
            Status = SystemConstants.Normal,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysUserRole { UserId = UserId, RoleId = RoleId }).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysRoleMenu { RoleId = RoleId, MenuId = BizCommonLeafId }).ExecuteAffrowsAsync();
        await _fsql.Update<SysMenu>()
            .Set(a => a.Domain, SysMenuDomains.Admin)
            .Where(a => a.MenuId == BizRootId)
            .ExecuteAffrowsAsync();
        var policyReader = Substitute.For<IClientPolicyReader>();
        policyReader.GetAsync("mud-biz-2026", Arg.Any<CancellationToken>()).Returns(
            new ClientPolicy("mud-biz-2026", true, ["/**"], []) { Domain = SysMenuDomains.Biz, DeviceType = "pc" });

        var routers = await new GetRoutersQueryHandler(_fsql, currentUser, policyReader)
            .Handle(new GetRoutersQuery(), CancellationToken.None);

        Assert.Empty(routers);
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("unknown-client", false, true)]
    [InlineData("disabled-client", true, false)]
    public async Task 缺失未知或停用客户端不得回退管理域(string? clientId, bool registered, bool enabled)
    {
        var handler = Handler(clientId, SysMenuDomains.Admin, registered, enabled);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetRoutersQuery(), CancellationToken.None));

        Assert.Equal(ErrorCodes.ClientDisabled, ex.ErrorCode);
        Assert.Equal("客户端不存在或已停用", ex.Message);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }
}
