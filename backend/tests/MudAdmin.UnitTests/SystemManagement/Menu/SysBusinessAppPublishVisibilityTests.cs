using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Menu;

/// <summary>
/// 业务应用闭环：草稿发布、菜单归属、可见范围与角色菜单交集、下架后从"我的应用"消失。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysBusinessAppPublishVisibilityTests : IDisposable
{
    private const long BizRootMenuId = 1L;
    private const long BizLeafMenuId = 2L;
    private const long RoleId = 2L;
    private const long GrantedUserId = 100L;
    private const long ScopeOnlyUserId = 200L;

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-bizapp-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly SysBusinessAppRepository _appRepository;
    private readonly SysMenuRepository _menuRepository;

    public SysBusinessAppPublishVisibilityTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysRole), typeof(SysUserRole), typeof(SysRoleMenu),
            typeof(SysUser), typeof(SysDept), typeof(SysBusinessApp), typeof(SysBusinessAppScope));
        AuditAop.Register(_fsql, TimeProvider.System);

        _fsql.Insert(new[]
        {
            Menu(BizRootMenuId, SystemConstants.TopParentId, "业务门户", "portal", SystemConstants.TypeDir),
            Menu(BizLeafMenuId, BizRootMenuId, "合同管理", "contract", SystemConstants.TypeMenu)
        }).ExecuteAffrows();
        _fsql.Insert(new SysRole
        {
            RoleId = RoleId,
            RoleName = "合同专员",
            RoleKey = "contract",
            RoleSort = 2,
            DataScope = "1",
            Status = SystemConstants.Normal,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrows();
        _fsql.Insert(new SysUserRole { UserId = GrantedUserId, RoleId = RoleId }).ExecuteAffrows();
        _fsql.Insert(new SysRoleMenu { RoleId = RoleId, MenuId = BizLeafMenuId }).ExecuteAffrows();
        _fsql.Insert(new SysUser
        {
            UserId = GrantedUserId,
            UserName = "granted",
            NickName = "授权用户",
            Status = SystemConstants.Normal,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrows();

        _appRepository = new SysBusinessAppRepository(_fsql);
        _menuRepository = new SysMenuRepository(_fsql);
    }

    private BusinessAppReferenceReader References => new(_fsql);

    private static SysMenu Menu(long id, long parentId, string name, string path, string type) => new()
    {
        MenuId = id,
        ParentId = parentId,
        MenuName = name,
        OrderNum = (int)id,
        MenuType = type,
        Path = path,
        Component = type == SystemConstants.TypeMenu ? "biz/contract/index" : null,
        IsFrame = SystemConstants.No,
        IsCache = SystemConstants.No,
        Visible = "0",
        Status = SystemConstants.Normal,
        Icon = "#",
        Domain = SysMenuDomains.Biz,
        CreateDept = 0,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = DateTime.UtcNow
    };

    private static ICurrentUser User(long userId, string deviceType = "pc")
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(false);
        currentUser.UserId.Returns(userId);
        currentUser.LoginUser.Returns(new LoginUser { UserId = userId, DeviceType = deviceType });
        return currentUser;
    }

    private async Task<long> AddDraftAsync(string code = "contract-portal", string name = "合同门户")
    {
        await new AddSysBusinessAppCommandHandler(_appRepository, References).Handle(new AddSysBusinessAppCommand(
            new SysBusinessAppBo
            {
                Code = code,
                Name = name,
                OwnerUserId = GrantedUserId,
                Description = "合同业务入口",
                Scopes = [new SysBusinessAppScopeBo { ScopeType = SysBusinessAppScopeTypes.All, ScopeId = 0 }]
            }), CancellationToken.None);

        var app = await _appRepository.GetByCodeAsync(code);
        Assert.NotNull(app);
        return app!.Id;
    }

    private async Task PublishAsync(long appId, int version)
        => await new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql), References)
            .Handle(new PublishSysBusinessAppCommand(appId, version), CancellationToken.None);

    private async Task AssignMenusAsync(long appId, int version, params long[] menuIds)
        => await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository,
                new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = menuIds, Version = version }), CancellationToken.None);

    [Fact]
    public async Task 无可用菜单的草稿发布被拒且不影响版本()
    {
        var appId = await AddDraftAsync();
        var handler = new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql), References);

        await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new PublishSysBusinessAppCommand(appId, 1), CancellationToken.None).AsTask());

        Assert.Equal(SysBusinessAppStatuses.Draft, (await _appRepository.GetAsync(appId))!.Status);
    }

    [Fact]
    public async Task 应用A的全员范围不得扩展到应用B()
    {
        var allApp = new SysBusinessApp { Id = 501, Code = "all", Name = "全员应用" };
        var restrictedApp = new SysBusinessApp { Id = 502, Code = "restricted", Name = "受限应用" };
        var scopes = new[]
        {
            new SysBusinessAppScope
            {
                BusinessAppId = allApp.Id,
                ScopeType = SysBusinessAppScopeTypes.All,
                ScopeId = 0
            },
            new SysBusinessAppScope
            {
                BusinessAppId = restrictedApp.Id,
                ScopeType = SysBusinessAppScopeTypes.Role,
                ScopeId = 999
            }
        };

        var visible = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(_fsql,
            GrantedUserId, [allApp, restrictedApp], scopes, CancellationToken.None);

        Assert.Equal(new[] { allApp.Id }, visible.OrderBy(id => id));
    }

    [Fact]
    public async Task 发布后按可见范围与角色菜单交集返回入口下架后消失()
    {
        var appId = await AddDraftAsync();

        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);

        await new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql), References)
            .Handle(new PublishSysBusinessAppCommand(appId, 2), CancellationToken.None);

        var published = await _appRepository.GetAsync(appId);
        Assert.Equal(SysBusinessAppStatuses.Published, published!.Status);

        var granted = await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None);
        var entry = Assert.Single(granted);
        Assert.Equal(appId, entry.Id);
        Assert.Equal(BizLeafMenuId, entry.Entry!.MenuId);

        // 范围命中（All）但没有任何角色菜单授权时，只能看到范围、拿不到入口。
        var apps = await _fsql.Select<SysBusinessApp>().ToListAsync();
        var scopes = await _fsql.Select<SysBusinessAppScope>().ToListAsync();
        var visible = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(_fsql,
            ScopeOnlyUserId, apps, scopes, CancellationToken.None);
        Assert.Contains(appId, visible);
        Assert.Empty(await new GetMySysBusinessAppsQueryHandler(_fsql, User(ScopeOnlyUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));

        await new OfflineSysBusinessAppCommandHandler(_appRepository)
            .Handle(new OfflineSysBusinessAppCommand(appId, 3), CancellationToken.None);

        Assert.Empty(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));
        Assert.Equal(SysBusinessAppStatuses.Offline, (await _appRepository.GetAsync(appId))!.Status);
    }

    [Fact]
    public async Task 停用角色不得扩大业务应用可见范围()
    {
        var app = new SysBusinessApp { Id = 503, Code = "role-only", Name = "角色应用" };
        await _fsql.Insert(app).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysBusinessAppScope
        {
            BusinessAppId = app.Id,
            ScopeType = SysBusinessAppScopeTypes.Role,
            ScopeId = RoleId
        }).ExecuteAffrowsAsync();

        var scopes = await _fsql.Select<SysBusinessAppScope>().Where(a => a.BusinessAppId == app.Id).ToListAsync();
        Assert.Contains(app.Id, await BusinessAppVisibility.ResolveVisibleAppIdsAsync(_fsql,
            GrantedUserId, [app], scopes, CancellationToken.None));

        await _fsql.Update<SysRole>().Set(a => a.Status, SystemConstants.Disable)
            .Where(a => a.RoleId == RoleId).ExecuteAffrowsAsync();

        Assert.Empty(await BusinessAppVisibility.ResolveVisibleAppIdsAsync(_fsql,
            GrantedUserId, [app], scopes, CancellationToken.None));
    }

    [Fact]
    public async Task 我的应用仅向APP返回Mobile入口()
    {
        var appId = await AddDraftAsync();
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);
        await new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql), References)
            .Handle(new PublishSysBusinessAppCommand(appId, 2), CancellationToken.None);

        Assert.Empty(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId, "app"))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));
        Assert.Single(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));

        await _fsql.Update<SysMenu>().Set(a => a.Mobile, true)
            .Where(a => a.MenuId == BizLeafMenuId).ExecuteAffrowsAsync();

        var entry = Assert.Single(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId, "app"))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));
        Assert.Equal(BizLeafMenuId, entry.Entry!.MenuId);
        Assert.True(entry.Entry.Mobile);
    }

    [Fact]
    public async Task 菜单局部更新保留省略的父级域应用与移动标识()
    {
        var appId = await AddDraftAsync();
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);
        await _fsql.Update<SysMenu>().Set(a => a.Mobile, true)
            .Where(a => a.MenuId == BizLeafMenuId).ExecuteAffrowsAsync();

        await new UpdateSysMenuCommandHandler(_menuRepository, new SysMenuReader(_fsql), _appRepository)
            .Handle(new UpdateSysMenuCommand(new SysMenuBo
            {
                MenuId = BizLeafMenuId,
                MenuName = "合同管理（改）"
            }), CancellationToken.None);

        var saved = await _menuRepository.GetAsync(BizLeafMenuId);
        Assert.NotNull(saved);
        Assert.Equal(BizRootMenuId, saved.ParentId);
        Assert.Equal(SysMenuDomains.Biz, saved.Domain);
        Assert.Equal(appId, saved.BusinessAppId);
        Assert.True(saved.Mobile);
        Assert.Equal("contract", saved.Path);
        Assert.Equal("biz/contract/index", saved.Component);
    }

    [Fact]
    public async Task 替换应用菜单跳过旧按钮并拒绝新按钮归属()
    {
        var appId = await AddDraftAsync();
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);
        await _fsql.Insert(new SysMenu
        {
            MenuId = 3,
            ParentId = BizLeafMenuId,
            MenuName = "合同按钮",
            OrderNum = 1,
            MenuType = SystemConstants.TypeButton,
            Domain = SysMenuDomains.Biz,
            BusinessAppId = appId,
            Mobile = true,
            Status = SystemConstants.Normal,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
        var handler = new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql));

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [3], Version = 2 }), CancellationToken.None).AsTask());
        await handler.Handle(new UpdateSysBusinessAppMenusCommand(appId,
            new SysBusinessAppMenusBo { MenuIds = [], Version = 2 }), CancellationToken.None);

        Assert.Null((await _menuRepository.GetAsync(BizLeafMenuId))!.BusinessAppId);
        Assert.Null((await _menuRepository.GetAsync(3))!.BusinessAppId);
    }

    [Fact]
    public async Task 父菜单边界变更同步直属按钮()
    {
        await _fsql.Update<SysMenu>().Set(a => a.BusinessAppId, 999L).Set(a => a.Mobile, true)
            .Where(a => a.MenuId == BizLeafMenuId).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysMenu
        {
            MenuId = 3,
            ParentId = BizLeafMenuId,
            MenuName = "合同按钮",
            OrderNum = 1,
            MenuType = SystemConstants.TypeButton,
            Domain = SysMenuDomains.Biz,
            BusinessAppId = 999L,
            Mobile = true,
            Status = SystemConstants.Normal,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
        var handler = new UpdateSysMenuCommandHandler(_menuRepository, new SysMenuReader(_fsql), _appRepository);

        await handler.Handle(new UpdateSysMenuCommand(new SysMenuBo
        {
            MenuId = BizLeafMenuId,
            Mobile = false
        }), CancellationToken.None);

        var button = await _menuRepository.GetAsync(3);
        Assert.NotNull(button);
        Assert.Equal(999L, button.BusinessAppId);
        Assert.False(button.Mobile);
    }

    [Fact]
    public async Task 应用详情菜单清单不返回按钮边界()
    {
        var appId = await AddDraftAsync();
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository, new SysMenuReader(_fsql))
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);
        await _fsql.Insert(new SysMenu
        {
            MenuId = 3,
            ParentId = BizLeafMenuId,
            MenuName = "合同按钮",
            OrderNum = 1,
            MenuType = SystemConstants.TypeButton,
            Domain = SysMenuDomains.Biz,
            BusinessAppId = appId,
            Mobile = true,
            Status = SystemConstants.Normal,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();

        var detail = await new GetSysBusinessAppQueryHandler(_fsql)
            .Handle(new GetSysBusinessAppQuery(appId), CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(new[] { BizRootMenuId, BizLeafMenuId }, detail.MenuIds.OrderBy(id => id));
    }

    [Fact]
    public async Task 菜单PUT传null应解除并持久化业务应用归属()
    {
        await _fsql.Update<SysMenu>()
            .Set(a => a.BusinessAppId, 999L)
            .Where(a => a.MenuId == BizLeafMenuId)
            .ExecuteAffrowsAsync();
        var handler = new UpdateSysMenuCommandHandler(_menuRepository, new SysMenuReader(_fsql), _appRepository);

        await handler.Handle(new UpdateSysMenuCommand(new SysMenuBo
        {
            MenuId = BizLeafMenuId,
            ParentId = BizRootMenuId,
            MenuType = SystemConstants.TypeMenu,
            Path = "contract",
            Domain = SysMenuDomains.Biz,
            BusinessAppId = null
        }), CancellationToken.None);

        var saved = await _fsql.Select<SysMenu>().Where(a => a.MenuId == BizLeafMenuId).FirstAsync();
        Assert.NotNull(saved);
        Assert.Null(saved.BusinessAppId);
    }

    [Fact]
    public async Task 跨应用祖先目录下的菜单不得挂载()
    {
        var appA = await AddDraftAsync();
        await AssignMenusAsync(appA, 1, BizRootMenuId);
        var appB = await AddDraftAsync("contract-portal-b", "合同门户B");

        var ex = await Assert.ThrowsAsync<ServiceException>(() => AssignMenusAsync(appB, 1, BizLeafMenuId));

        Assert.Contains("已归属其他业务应用", ex.Message);
        Assert.Null((await _menuRepository.GetAsync(BizLeafMenuId))!.BusinessAppId);
    }

    [Fact]
    public async Task 未归属公共目录下的菜单允许挂载发布并可在路由中解析()
    {
        var appId = await AddDraftAsync();
        await AssignMenusAsync(appId, 1, BizLeafMenuId);

        await PublishAsync(appId, 2);

        var entry = Assert.Single(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));
        Assert.Equal("/portal/contract", entry.Entry!.Path);
        Assert.Null((await _menuRepository.GetAsync(BizRootMenuId))!.BusinessAppId);

        var currentUser = User(GrantedUserId);
        currentUser.ClientId.Returns("mud-biz-2026");
        var policyReader = Substitute.For<IClientPolicyReader>();
        policyReader.GetAsync("mud-biz-2026", Arg.Any<CancellationToken>())
            .Returns(new ClientPolicy("mud-biz-2026", true, ["/**"], [])
            {
                Domain = SysMenuDomains.Biz,
                DeviceType = "pc"
            });
        var routers = await new GetRoutersQueryHandler(_fsql, currentUser, policyReader)
            .Handle(new GetRoutersQuery(), CancellationToken.None);

        var root = Assert.Single(routers);
        Assert.Equal("/portal", root.Path);
        Assert.Equal("contract", Assert.Single(root.Children!).Path);
    }

    [Fact]
    public async Task 已发布应用停用入口菜单被拒绝()
    {
        var appId = await AddDraftAsync();
        await AssignMenusAsync(appId, 1, BizRootMenuId, BizLeafMenuId);
        await PublishAsync(appId, 2);

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(() =>
            new UpdateSysMenuCommandHandler(_menuRepository, new SysMenuReader(_fsql), _appRepository)
                .Handle(new UpdateSysMenuCommand(new SysMenuBo
                {
                    MenuId = BizLeafMenuId,
                    Status = SystemConstants.Disable
                }), CancellationToken.None).AsTask());

        Assert.Contains("已发布", ex.Message);
    }

    [Fact]
    public async Task 已发布应用清空菜单被拒绝()
    {
        var appId = await AddDraftAsync();
        await AssignMenusAsync(appId, 1, BizRootMenuId, BizLeafMenuId);
        await PublishAsync(appId, 2);

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(() => AssignMenusAsync(appId, 3));

        Assert.Contains("已发布", ex.Message);
    }

    [Fact]
    public async Task 草稿清空菜单后可删除且下架应用无菜单可删除()
    {
        var draftId = await AddDraftAsync();
        await AssignMenusAsync(draftId, 1, BizLeafMenuId);
        await AssignMenusAsync(draftId, 2);
        var handler = new DeleteSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql));
        await handler.Handle(new DeleteSysBusinessAppCommand([draftId]), CancellationToken.None);
        Assert.Null(await _appRepository.GetAsync(draftId));

        var offlineId = await AddDraftAsync("offline-portal", "已下架门户");
        await AssignMenusAsync(offlineId, 1, BizLeafMenuId);
        await PublishAsync(offlineId, 2);
        await new OfflineSysBusinessAppCommandHandler(_appRepository)
            .Handle(new OfflineSysBusinessAppCommand(offlineId, 3), CancellationToken.None);
        await AssignMenusAsync(offlineId, 4);

        await handler.Handle(new DeleteSysBusinessAppCommand([offlineId]), CancellationToken.None);
        Assert.Null(await _appRepository.GetAsync(offlineId));
    }

    [Fact]
    public async Task 已发布应用与空ID批量删除被拒绝()
    {
        var publishedId = await AddDraftAsync();
        await AssignMenusAsync(publishedId, 1, BizLeafMenuId);
        await PublishAsync(publishedId, 2);
        var handler = new DeleteSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql));

        var publishedEx = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteSysBusinessAppCommand([publishedId]), CancellationToken.None).AsTask());
        Assert.Contains("已发布", publishedEx.Message);

        var emptyEx = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteSysBusinessAppCommand([]), CancellationToken.None).AsTask());
        Assert.Contains("请选择", emptyEx.Message);
    }

    [Fact]
    public async Task 批量删除多个空应用全部生效()
    {
        var first = await AddDraftAsync("batch-a", "批量A");
        var second = await AddDraftAsync("batch-b", "批量B");

        await new DeleteSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql))
            .Handle(new DeleteSysBusinessAppCommand([first, second]), CancellationToken.None);

        Assert.Null(await _appRepository.GetAsync(first));
        Assert.Null(await _appRepository.GetAsync(second));
    }

    [Fact]
    public async Task 失效可见范围目标不得保存或发布()
    {
        var addEx = await Assert.ThrowsAsync<ServiceException>(() =>
            new AddSysBusinessAppCommandHandler(_appRepository, References).Handle(new AddSysBusinessAppCommand(
                new SysBusinessAppBo
                {
                    Code = "bad-scope",
                    Name = "坏范围",
                    OwnerUserId = GrantedUserId,
                    Scopes = [new SysBusinessAppScopeBo { ScopeType = SysBusinessAppScopeTypes.Role, ScopeId = 999 }]
                }), CancellationToken.None).AsTask());
        Assert.Contains("角色", addEx.Message);

        var appId = await AddDraftAsync();
        await AssignMenusAsync(appId, 1, BizLeafMenuId);
        await _fsql.Insert(new SysBusinessAppScope
        {
            BusinessAppId = appId,
            ScopeType = SysBusinessAppScopeTypes.Role,
            ScopeId = 999
        }).ExecuteAffrowsAsync();

        var publishEx = await Assert.ThrowsAsync<ServiceException>(() => PublishAsync(appId, 2));
        Assert.Contains("角色", publishEx.Message);
    }

    [Fact]
    public async Task 我的应用入口携带菜单查询参数()
    {
        var appId = await AddDraftAsync();
        await AssignMenusAsync(appId, 1, BizLeafMenuId);
        await _fsql.Update<SysMenu>().Set(a => a.QueryParam, "tab=all")
            .Where(a => a.MenuId == BizLeafMenuId).ExecuteAffrowsAsync();
        await PublishAsync(appId, 2);

        var entry = Assert.Single(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));

        Assert.Equal("tab=all", entry.Entry!.QueryParam);
    }

    [Fact]
    public async Task 我的应用跳过祖先归属其他应用的入口()
    {
        const long appId = 601L;
        const long foreignAppId = 999L;
        await _fsql.Update<SysMenu>().Set(a => a.BusinessAppId, foreignAppId)
            .Where(a => a.MenuId == BizRootMenuId).ExecuteAffrowsAsync();
        await _fsql.Update<SysMenu>().Set(a => a.BusinessAppId, appId)
            .Where(a => a.MenuId == BizLeafMenuId).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysBusinessApp
        {
            Id = appId,
            Code = "published-legacy",
            Name = "历史应用",
            OwnerUserId = GrantedUserId,
            Status = SysBusinessAppStatuses.Published,
            Version = 1,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
        await _fsql.Insert(new SysBusinessAppScope
        {
            BusinessAppId = appId,
            ScopeType = SysBusinessAppScopeTypes.All,
            ScopeId = 0
        }).ExecuteAffrowsAsync();

        Assert.Empty(await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None));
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
