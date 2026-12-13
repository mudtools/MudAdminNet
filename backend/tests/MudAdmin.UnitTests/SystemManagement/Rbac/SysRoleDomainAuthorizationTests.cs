using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>
/// 角色按域授权（docs/需求说明-02-组织机构权限架构.md，Sqlite 真实映射）：
/// 授权树与勾选集合按域裁剪；按域替换只清理目标域关联；跨域提交由域校验拦截。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysRoleDomainAuthorizationTests : IDisposable
{
    private const long AdminLeafId = 2L;
    private const long BizLeafId = 11L;
    private const long RoleId = 3L;
    private const long UserId = 100L;

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"mudadmin-role-domain-{Guid.NewGuid():N}.db");

    private readonly IFreeSql _fsql;
    private readonly SysRoleRepository _repository;

    public SysRoleDomainAuthorizationTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysUser), typeof(SysUserRole), typeof(SysRole),
            typeof(SysRoleMenu), typeof(SysDept));
        AuditAop.Register(_fsql, TimeProvider.System);

        _fsql.Insert(new[]
        {
            Menu(1L, SystemConstants.TopParentId, "系统管理", "system", SystemConstants.TypeDir, SysMenuDomains.Admin),
            Menu(AdminLeafId, 1L, "用户管理", "user", SystemConstants.TypeMenu, SysMenuDomains.Admin,
                perms: "system:user:list"),
            Menu(10L, SystemConstants.TopParentId, "我的任务", "task", SystemConstants.TypeDir, SysMenuDomains.Biz),
            Menu(BizLeafId, 10L, "我的待办", "taskWaiting", SystemConstants.TypeMenu, SysMenuDomains.Biz,
                perms: "workflow:task:list"),
            // 依赖反查样本：写权限同时存在隐藏 C 菜单与 F 按钮，反查必须只命中 F 按钮
            Menu(20L, 1L, "角色修改", "roleEdit", SystemConstants.TypeButton, SysMenuDomains.Admin,
                perms: "system:role:edit"),
            Menu(21L, 1L, "角色查询", "roleQuery", SystemConstants.TypeButton, SysMenuDomains.Admin,
                perms: "system:role:query"),
            Menu(22L, 1L, "角色修改页", "roleEditPage", SystemConstants.TypeMenu, SysMenuDomains.Admin,
                perms: "system:role:edit")
        }).ExecuteAffrows();

        _fsql.Insert(new SysRole
        {
            RoleId = RoleId,
            RoleName = "跨端角色",
            RoleKey = "cross",
            RoleSort = 1,
            DataScope = "1",
            MenuCheckStrictly = true,
            DeptCheckStrictly = true,
            Status = SystemConstants.Normal,
            DelFlag = "0",
            Version = 1,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrows();

        _fsql.Insert(new[]
        {
            new SysRoleMenu { RoleId = RoleId, MenuId = AdminLeafId },
            new SysRoleMenu { RoleId = RoleId, MenuId = BizLeafId }
        }).ExecuteAffrows();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        currentUser.UserId.Returns(UserId);
        _repository = new SysRoleRepository(_fsql, currentUser, Substitute.For<IDataScopeService>());
    }

    private static SysMenu Menu(long id, long parentId, string name, string path, string type, string domain,
        string? perms = null) => new()
    {
        MenuId = id,
        ParentId = parentId,
        MenuName = name,
        OrderNum = (int)id,
        MenuType = type,
        Path = path,
        Component = type == SystemConstants.TypeMenu ? $"{path}/index" : null,
        Perms = perms,
        IsFrame = SystemConstants.No,
        IsCache = SystemConstants.No,
        Visible = "0",
        Status = SystemConstants.Normal,
        Icon = "#",
        Domain = domain,
        CreateDept = 0,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = DateTime.UtcNow
    };

    private GetRoleMenuTreeSelectQueryHandler TreeHandler()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        currentUser.UserId.Returns(UserId);
        return new GetRoleMenuTreeSelectQueryHandler(_fsql, currentUser, _repository, new SysMenuReader(_fsql));
    }

    [Fact]
    public async Task 授权树与勾选集合只含目标域()
    {
        var admin = await TreeHandler().Handle(new GetRoleMenuTreeSelectQuery(RoleId, SysMenuDomains.Admin),
            CancellationToken.None);

        Assert.Equal([AdminLeafId], admin.CheckedKeys.ToArray());
        var adminRoot = Assert.Single(admin.Menus);
        Assert.Equal("系统管理", adminRoot.Label);

        var biz = await TreeHandler().Handle(new GetRoleMenuTreeSelectQuery(RoleId, SysMenuDomains.Biz),
            CancellationToken.None);

        Assert.Equal([BizLeafId], biz.CheckedKeys.ToArray());
        Assert.Equal("我的任务", Assert.Single(biz.Menus).Label);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mobile")]
    public async Task 授权树缺少或非法域应拒绝(string? domain)
    {
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await TreeHandler().Handle(new GetRoleMenuTreeSelectQuery(RoleId, domain), CancellationToken.None));

        Assert.Equal("菜单所属域非法", ex.Message);
    }

    [Fact]
    public async Task 授权视图应对非超管返回本域全量目录()
    {
        // 非超管且自身无角色关联：默认导航视图为空树
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(false);
        currentUser.UserId.Returns(UserId);
        var handler = new GetRoleMenuTreeSelectQueryHandler(_fsql, currentUser, _repository, new SysMenuReader(_fsql));

        var navigation = await handler.Handle(
            new GetRoleMenuTreeSelectQuery(RoleId, SysMenuDomains.Admin), CancellationToken.None);
        Assert.Empty(navigation.Menus);

        // 授权视图：返回本域全量目录与目标角色勾选集合，供委派管理员给人授权
        var authorization = await handler.Handle(
            new GetRoleMenuTreeSelectQuery(RoleId, SysMenuDomains.Admin, AuthorizationView: true),
            CancellationToken.None);
        Assert.Equal("系统管理", Assert.Single(authorization.Menus).Label);
        Assert.Equal([AdminLeafId], authorization.CheckedKeys.ToArray());
    }

    [Fact]
    public async Task 按权限码反查只命中F型按钮()
    {
        var reader = new SysMenuReader(_fsql);

        var ids = await reader.GetMenuIdsByPermsAsync(SysMenuDomains.Admin, ["system:role:edit"],
            CancellationToken.None);

        // 22 号 C 菜单同码但非按钮，必须排除
        Assert.Equal([20L], ids.ToArray());
    }

    [Fact]
    public async Task 取菜单权限码应忽略空权限()
    {
        var reader = new SysMenuReader(_fsql);

        var perms = await reader.GetMenuPermsAsync(SysMenuDomains.Admin, [1L, AdminLeafId, 20L],
            CancellationToken.None);

        Assert.Equal(2, perms.Count);
        Assert.Contains("system:user:list", perms);
        Assert.Contains("system:role:edit", perms);
    }

    [Fact]
    public async Task 按域替换只清理目标域关联()
    {
        await _repository.ReplaceMenusAsync(RoleId, SysMenuDomains.Admin, [], CancellationToken.None);

        var remaining = await _fsql.Select<SysRoleMenu>().Where(a => a.RoleId == RoleId)
            .ToListAsync(a => a.MenuId, CancellationToken.None);

        Assert.Equal([BizLeafId], remaining.ToArray());
    }

    [Fact]
    public async Task 按域替换写入目标域且另一域保持原样()
    {
        await _repository.ReplaceMenusAsync(RoleId, SysMenuDomains.Admin, [1L, AdminLeafId], CancellationToken.None);

        var remaining = await _fsql.Select<SysRoleMenu>().Where(a => a.RoleId == RoleId).OrderBy(a => a.MenuId)
            .ToListAsync(a => a.MenuId, CancellationToken.None);

        Assert.Equal([1L, AdminLeafId, BizLeafId], remaining.ToArray());
    }

    [Fact]
    public async Task 域校验应拒绝跨域或不存在菜单()
    {
        var reader = new SysMenuReader(_fsql);

        Assert.Equal(1, await reader.CountInDomainAsync(SysMenuDomains.Admin, [AdminLeafId],
            CancellationToken.None));
        // 业务域菜单出现在管理域提交集合中：只统计同域命中数，由用例判定不等即拒绝
        Assert.Equal(0, await reader.CountInDomainAsync(SysMenuDomains.Admin, [BizLeafId],
            CancellationToken.None));
        Assert.Equal(0, await reader.CountInDomainAsync(SysMenuDomains.Admin, [9999L], CancellationToken.None));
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
