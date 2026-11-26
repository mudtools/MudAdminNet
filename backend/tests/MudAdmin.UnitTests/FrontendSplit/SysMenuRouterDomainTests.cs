using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.FrontendSplit;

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
    private const long BusinessAppId = 999L;
    private const long UserId = 100L;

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
        _fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysBusinessApp), typeof(SysBusinessAppScope));
        AuditAop.Register(_fsql, TimeProvider.System);

        _fsql.Insert(new[]
        {
            Menu(AdminRootId, SystemConstants.TopParentId, "系统管理", "system", SystemConstants.TypeDir,
                SysMenuDomains.Admin),
            Menu(AdminLeafId, AdminRootId, "用户管理", "user", SystemConstants.TypeMenu, SysMenuDomains.Admin),
            Menu(BizRootId, SystemConstants.TopParentId, "业务门户", "portal", SystemConstants.TypeDir, SysMenuDomains.Biz),
            Menu(BizCommonLeafId, BizRootId, "个人中心", "profile", SystemConstants.TypeMenu, SysMenuDomains.Biz),
            Menu(BizAppLeafId, BizRootId, "合同管理", "contract", SystemConstants.TypeMenu, SysMenuDomains.Biz,
                BusinessAppId)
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
        long? businessAppId = null) => new()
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
        Status = SystemConstants.Normal,
        Icon = "#",
        Domain = domain,
        BusinessAppId = businessAppId,
        CreateDept = 0,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = DateTime.UtcNow
    };

    private GetRoutersQueryHandler Handler(string clientId, string domain)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        currentUser.UserId.Returns(UserId);
        currentUser.ClientId.Returns(clientId);

        var policyReader = Substitute.For<IClientPolicyReader>();
        policyReader.GetAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(new ClientPolicy(clientId, true, ["/**"], []) { Domain = domain, DeviceType = "pc" });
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
        Assert.Equal(new[] { "profile", "contract" }, root.Children!.Select(child => child.Path).ToArray());

        await _fsql.Update<SysBusinessApp>()
            .Set(a => a.Status, SysBusinessAppStatuses.Offline)
            .Where(a => a.Id == BusinessAppId)
            .ExecuteAffrowsAsync();

        var afterOffline = await handler.Handle(new GetRoutersQuery(), CancellationToken.None);
        var offlineRoot = Assert.Single(afterOffline);
        Assert.Equal("profile", Assert.Single(offlineRoot.Children!).Path);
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
