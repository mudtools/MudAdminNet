using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.FrontendSplit;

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

        _appRepository = new SysBusinessAppRepository(_fsql);
        _menuRepository = new SysMenuRepository(_fsql);
    }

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

    private async Task<long> AddDraftAsync()
    {
        await new AddSysBusinessAppCommandHandler(_appRepository).Handle(new AddSysBusinessAppCommand(
            new SysBusinessAppBo
            {
                Code = "contract-portal",
                Name = "合同门户",
                OwnerUserId = GrantedUserId,
                Description = "合同业务入口",
                Scopes = [new SysBusinessAppScopeBo { ScopeType = SysBusinessAppScopeTypes.All, ScopeId = 0 }]
            }), CancellationToken.None);

        var app = await _appRepository.GetByCodeAsync("contract-portal");
        Assert.NotNull(app);
        return app!.Id;
    }

    [Fact]
    public async Task 无可用菜单的草稿发布被拒且不影响版本()
    {
        var appId = await AddDraftAsync();
        var handler = new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql));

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

        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository)
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);

        await new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql))
            .Handle(new PublishSysBusinessAppCommand(appId, 2), CancellationToken.None);

        var published = await _appRepository.GetAsync(appId);
        Assert.Equal(SysBusinessAppStatuses.Published, published!.Status);

        var granted = await new GetMySysBusinessAppsQueryHandler(_fsql, User(GrantedUserId))
            .Handle(new GetMySysBusinessAppsQuery(), CancellationToken.None);
        var entry = Assert.Single(granted);
        Assert.Equal(appId, entry.Id);
        Assert.Equal(BizLeafMenuId, entry.Entry!.MenuId);
        Assert.True(entry.CanEnter);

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
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository)
            .Handle(new UpdateSysBusinessAppMenusCommand(appId,
                new SysBusinessAppMenusBo { MenuIds = [BizRootMenuId, BizLeafMenuId], Version = 1 }), CancellationToken.None);
        await new PublishSysBusinessAppCommandHandler(_appRepository, new SysMenuReader(_fsql))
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
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository)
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
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository)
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
        var handler = new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository);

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
        await new UpdateSysBusinessAppMenusCommandHandler(_appRepository, _menuRepository)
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
