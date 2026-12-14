using MudAdmin.Api.Contracts.Integration;
using Microsoft.Data.Sqlite;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.Testing;
using MudAdmin.Identity;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 权限装配回归（docs/需求说明-02-组织机构权限架构.md + docs/需求说明-02-组织机构权限架构.md，Sqlite 临时库 + 真实映射）：
/// 停用角色/菜单不授权；DataScopeRoleMap 按菜单归属角色子集；停用 superadmin 角色不授超管；
/// 权限码按会话客户端所属域过滤；客户端未登记/停用不装配。
/// </summary>
public sealed class LoginUserBuilderTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_lub_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;
    private LoginUserStore _loginUsers = null!;
    private LoginUserBuilder _builder = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminTestWeb(configuration, []);
        _provider = services.BuildServiceProvider();

        _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure<SysUser>();
        _raw.CodeFirst.SyncStructure<SysRole>();
        _raw.CodeFirst.SyncStructure<SysMenu>();
        _raw.CodeFirst.SyncStructure<SysDept>();
        _raw.CodeFirst.SyncStructure<SysPost>();
        _raw.CodeFirst.SyncStructure<SysUserRole>();
        _raw.CodeFirst.SyncStructure<SysRoleMenu>();
        _raw.CodeFirst.SyncStructure<SysUserPost>();
        _raw.CodeFirst.SyncStructure<SysUserDept>();

        var clientInfo = Substitute.For<IClientInfo>();
        // 客户端策略读取放在 Persistence.FreeSql（需 Redis 缓存），此处用替身只验证装配侧的域过滤语义；
        // 读取实现本身由 SysClientMonitorTests 覆盖。
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<string>() switch
            {
                "c1" => new ClientPolicy("c1", true, ["/**"], []) { Domain = SysMenuDomains.Admin, DeviceType = "pc" },
                "b1" => new ClientPolicy("b1", true, ["/**"], []) { Domain = SysMenuDomains.Biz, DeviceType = "pc" },
                "d1" => new ClientPolicy("d1", false, ["/**"], []) { Domain = SysMenuDomains.Admin, DeviceType = "pc" },
                _ => null
            });
        _loginUsers = new LoginUserStore(_raw);
        _builder = new LoginUserBuilder(_loginUsers, clientInfo, Substitute.For<IIpLocationService>(), policies);
        Seed();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    private void Seed()
    {
        _raw.Insert(new List<SysDept>
        {
            new() { DeptId = 10, DeptName = "测试部门", Ancestors = "0", Status = "0" },
            new() { DeptId = 20, DeptName = "兼职部门", Ancestors = "0", Status = "0" }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysUser>
        {
            new() { UserId = 100, UserName = "tester", NickName = "测试员", Password = "x", Status = "0", DeptId = 10 },
            new() { UserId = 101, UserName = "disabled-admin", NickName = "停用超管", Password = "x", Status = "0", DeptId = 10 },
            new() { UserId = SystemConstants.SuperAdminUserId, UserName = "admin", NickName = "内置超管", Password = "x", Status = "0", DeptId = 10 }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysRole>
        {
            new() { RoleId = 1, RoleName = "宽范围角色", RoleKey = "wide", DataScope = "1", Status = "0" },
            new() { RoleId = 2, RoleName = "普通角色", RoleKey = "common", DataScope = "5", Status = "0" },
            new() { RoleId = 3, RoleName = "停用角色", RoleKey = "disabled", DataScope = "1", Status = "1" },
            new() { RoleId = 4, RoleName = "停用超管角色", RoleKey = "superadmin", DataScope = "1", Status = "1" }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysMenu>
        {
            new() { MenuId = 1000, MenuName = "用户查询", MenuType = "F", Perms = "system:user:list", Status = "0" },
            new() { MenuId = 1001, MenuName = "角色查询", MenuType = "F", Perms = "system:role:list", Status = "0" },
            new() { MenuId = 1002, MenuName = "停用菜单", MenuType = "F", Perms = "system:menu:list", Status = "1" },
            // 业务域菜单：由同一角色授予，但只应进入 biz 域会话
            new() { MenuId = 1003, MenuName = "我的待办", MenuType = "F", Perms = "workflow:task:list", Status = "0",
                Domain = SysMenuDomains.Biz
            },
            // 写权限：登录期应兜底展开出只读依赖 system:role:query
            new() { MenuId = 1004, MenuName = "角色修改", MenuType = "F", Perms = "system:role:edit", Status = "0" }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysUserRole>
        {
            new() { UserId = 100, RoleId = 1 },
            new() { UserId = 100, RoleId = 2 },
            new() { UserId = 100, RoleId = 3 },
            new() { UserId = 101, RoleId = 4 }
        }).ExecuteAffrows();
        // 一人多部门：10 为主部门，20 为兼职（主部门必须置于集合内）
        _raw.Insert(new List<SysUserDept>
        {
            new() { UserId = 100, DeptId = 10, IsPrimary = SysUserDept.PrimaryFlag },
            new() { UserId = 100, DeptId = 20, IsPrimary = SysUserDept.SecondaryFlag }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysRoleMenu>
        {
            new() { RoleId = 2, MenuId = 1000 },
            new() { RoleId = 3, MenuId = 1001 },
            new() { RoleId = 2, MenuId = 1002 },
            new() { RoleId = 2, MenuId = 1003 },
            new() { RoleId = 2, MenuId = 1004 }
        }).ExecuteAffrows();
    }

    [Fact]
    public async Task 仅授予写权限时应展开只读依赖且数据范围映射同源()
    {
        var user = await _loginUsers.GetAsync(100);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        Assert.Contains("system:role:edit", login.MenuPermission);
        // 登录兜底展开：写权限自动带出只读查询，避免"按钮可见但点开详情 403"
        Assert.Contains("system:role:query", login.MenuPermission);
        // 数据范围映射必须与展开结果同源：补出的码归属实际授予它的角色
        Assert.True(login.DataScopeRoleMap.TryGetValue("system:role:query", out var ids));
        Assert.Equal([2L], ids);
    }

    [Fact]
    public async Task 停用角色与停用菜单不应授予权限()
    {
        var user = await _loginUsers.GetAsync(100);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        Assert.Contains("system:user:list", login.MenuPermission);
        Assert.DoesNotContain("system:role:list", login.MenuPermission); // 停用角色
        Assert.DoesNotContain("system:menu:list", login.MenuPermission); // 停用菜单
        Assert.Equal(2, login.Roles.Count);
        Assert.DoesNotContain(login.Roles, r => r.RoleId == 3);
    }

    [Fact]
    public async Task 数据范围映射应仅含实际授予菜单的角色()
    {
        var user = await _loginUsers.GetAsync(100);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        // system:user:list 仅由角色2（SELF）授予；角色1（ALL）不持有该菜单，不得参与放大
        Assert.NotNull(login);
        Assert.True(login.DataScopeRoleMap.TryGetValue("system:user:list", out var ids));
        Assert.Equal([2L], ids);
    }

    [Fact]
    public async Task 停用超管角色不应授予超管()
    {
        var user = await _loginUsers.GetAsync(101);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        Assert.False(login.IsSuperAdmin);
        Assert.DoesNotContain(PermissionConstants.AllPermission, login.MenuPermission);
    }

    [Fact]
    public async Task 内置超管用户应获通配权限()
    {
        var user = await _loginUsers.GetAsync(SystemConstants.SuperAdminUserId);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        Assert.True(login.IsSuperAdmin);
        Assert.Contains(PermissionConstants.AllPermission, login.MenuPermission);
    }

    [Fact]
    public async Task 权限码应按会话客户端所属域过滤()
    {
        var user = await _loginUsers.GetAsync(100);

        var adminLogin = await _builder.BuildAsync(user!, "c1", "pc");
        var bizLogin = await _builder.BuildAsync(user!, "b1", "pc");

        Assert.NotNull(adminLogin);
        Assert.NotNull(bizLogin);
        // 管理域只含 admin 菜单权限码
        Assert.Contains("system:user:list", adminLogin.MenuPermission);
        Assert.DoesNotContain("workflow:task:list", adminLogin.MenuPermission);
        // 业务域只含 biz 菜单权限码
        Assert.Contains("workflow:task:list", bizLogin.MenuPermission);
        Assert.DoesNotContain("system:user:list", bizLogin.MenuPermission);
        // 数据权限映射同步按域过滤
        Assert.False(adminLogin.DataScopeRoleMap.ContainsKey("workflow:task:list"));
        Assert.True(bizLogin.DataScopeRoleMap.TryGetValue("workflow:task:list", out var ids));
        Assert.Equal([2L], ids);
    }

    [Fact]
    public async Task 多部门应装配且主部门之外仅作兼职()
    {
        var user = await _loginUsers.GetAsync(100);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        // 数据权限口径只取主部门（dept_id），兼职不进谓词
        Assert.Equal(10, login.DeptId);
        Assert.Equal([10L, 20L], login.DeptIds);
    }

    [Fact]
    public async Task 无关联行时应回退冗余主部门列()
    {
        var user = await _loginUsers.GetAsync(SystemConstants.SuperAdminUserId);
        var login = await _builder.BuildAsync(user!, "c1", "pc");

        Assert.NotNull(login);
        Assert.Equal([10L], login.DeptIds);
    }

    [Fact]
    public async Task 客户端未登记或已停用不应装配登录用户()
    {
        var user = await _loginUsers.GetAsync(100);

        Assert.Null(await _builder.BuildAsync(user!, "not-registered", "pc"));
        Assert.Null(await _builder.BuildAsync(user!, "d1", "pc"));
        Assert.Null(await _builder.BuildAsync(user!, null, "pc"));
    }
}