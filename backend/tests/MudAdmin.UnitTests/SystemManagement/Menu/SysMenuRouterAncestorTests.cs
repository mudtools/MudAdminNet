using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.SystemManagement.Menu;

/// <summary>路由读侧祖先闭包：角色只授权叶子时，仍能拿到分组目录与根目录。</summary>
public sealed class SysMenuRouterAncestorTests : IDisposable
{
    private const long RootMenuId = 1L;
    private const long GroupMenuId = 2L;
    private const long LeafMenuId = 3L;
    private const long RoleId = 2L;
    private const long UserId = 100L;

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-router-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public SysMenuRouterAncestorTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysRole), typeof(SysUserRole), typeof(SysRoleMenu));

        _fsql.Insert(new[]
        {
            Menu(RootMenuId, SystemConstants.TopParentId, "工作流", 1, SystemConstants.TypeDir, "workflow", null),
            Menu(GroupMenuId, RootMenuId, "流程管理", 1, SystemConstants.TypeDir, "process", null),
            Menu(LeafMenuId, GroupMenuId, "流程定义", 1, SystemConstants.TypeMenu, "definition",
                "workflow/processDefinition/index")
        }).ExecuteAffrows();
        _fsql.Insert(new SysRole
        {
            RoleId = RoleId,
            RoleName = "普通角色",
            RoleKey = "common",
            RoleSort = 2,
            DataScope = "1",
            Status = SystemConstants.Normal,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrows();
        _fsql.Insert(new SysUserRole { UserId = UserId, RoleId = RoleId }).ExecuteAffrows();
        // 只授权叶子，不授权父目录
        _fsql.Insert(new SysRoleMenu { RoleId = RoleId, MenuId = LeafMenuId }).ExecuteAffrows();
    }

    [Fact]
    public async Task 仅授权叶子时路由应补齐祖先目录且不写授权表()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(false);
        currentUser.UserId.Returns(UserId);
        currentUser.ClientId.Returns("admin-client");
        var policyReader = Substitute.For<IClientPolicyReader>();
        policyReader.GetAsync("admin-client", Arg.Any<CancellationToken>())
            .Returns(new ClientPolicy("admin-client", true, [], []) { Domain = SysMenuDomains.Admin });
        var handler = new GetRoutersQueryHandler(_fsql, currentUser, policyReader);

        var routers = await handler.Handle(new GetRoutersQuery(), CancellationToken.None);

        var root = Assert.Single(routers);
        Assert.Equal("/workflow", root.Path);
        var group = Assert.Single(root.Children!);
        Assert.Equal("process", group.Path);
        var leaf = Assert.Single(group.Children!);
        Assert.Equal("definition", leaf.Path);
        Assert.Equal("workflow/processDefinition/index", leaf.Component);

        Assert.Equal(1, await _fsql.Select<SysRoleMenu>().CountAsync());
    }

    private static SysMenu Menu(long id, long parentId, string name, int order, string type, string path,
        string? component)
        => new()
        {
            MenuId = id,
            ParentId = parentId,
            MenuName = name,
            OrderNum = order,
            MenuType = type,
            Path = path,
            Component = component,
            IsFrame = SystemConstants.No,
            IsCache = SystemConstants.No,
            Visible = "0",
            Status = SystemConstants.Normal,
            Icon = "#",
            CreateDept = InstallSeedData.RootDeptId,
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = DateTime.UtcNow
        };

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
