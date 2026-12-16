using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 公网演示站点启动红线守卫：仅 Demo 画像生效，共享账号存在白名单外授权即拒绝启动。
/// </summary>
public sealed class DemoSiteGuardHostedServiceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-demo-guard-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private ServiceProvider? _provider;

    /// <summary>账号/角色/授权/菜单所需的最小表集（进程内建一次），用例复制独立文件。</summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "demo_site_guard",
        fsql =>
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysRole), typeof(SysRoleMenu),
                typeof(SysUser), typeof(SysUserRole));

            var now = DateTime.UtcNow;
            fsql.Insert(new SysRole
            {
                RoleId = InstallSeedData.DemoViewerRoleId,
                RoleName = "演示管理员",
                RoleKey = "demo_viewer",
                RoleSort = 5,
                DataScope = "4",
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateTime = now
            }).ExecuteAffrows();

            var menuId = 1761900000000000100L;
            foreach (var perms in InstallSeedData.DemoViewerMenuPerms)
            {
                fsql.Insert(BuildMenu(menuId++, perms)).ExecuteAffrows();
            }

            // 白名单外菜单：越界授权断言的目标
            fsql.Insert(BuildMenu(menuId, "system:user:list")).ExecuteAffrows();
        }));

    public DemoSiteGuardHostedServiceTests()
    {
        File.Copy(SchemaTemplatePath.Value, _databasePath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
    }

    [Fact]
    public async Task 非Demo画像不检查直接返回()
    {
        await CreateGuard("Single").StartAsync(CancellationToken.None);

        // 未做任何授权，也不应触发任何异常或拒绝启动
        Assert.Equal(0L, await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId).CountAsync());
    }

    [Fact]
    public async Task 共享账号未创建时跳过检查()
    {
        await CreateGuard("Demo").StartAsync(CancellationToken.None);

        Assert.False(await _fsql.Select<SysUser>()
            .Where(user => user.UserId == SystemConstants.DemoAccountUserId).AnyAsync());
    }

    [Fact]
    public async Task 白名单内授权应通过检查()
    {
        await SeedAccountAndGrantsAsync(whitelistOnly: true);

        await CreateGuard("Demo").StartAsync(CancellationToken.None);

        Assert.True(await _fsql.Select<SysUser>()
            .Where(user => user.UserId == SystemConstants.DemoAccountUserId).AnyAsync());
    }

    [Fact]
    public async Task 白名单外授权应拒绝启动()
    {
        await SeedAccountAndGrantsAsync(whitelistOnly: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateGuard("Demo").StartAsync(CancellationToken.None));

        Assert.Contains("红线", exception.Message, StringComparison.Ordinal);
        Assert.Contains("system:user:list", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>只按单一角色扫描会漏掉「给共享账号追加其他含越界授权的角色」，守卫必须按全部启用角色求并集。</summary>
    [Fact]
    public async Task 多角色叠加越界授权应拒绝启动()
    {
        await SeedAccountAsync();
        await LinkRoleAsync(InstallSeedData.DemoViewerRoleId);
        await GrantAsync(InstallSeedData.DemoViewerRoleId,
            Enumerable.Range(0, InstallSeedData.DemoViewerMenuPerms.Count).Select(WhitelistMenuId).ToArray());
        await SeedRoleAsync(ExtraRoleId, "auditor");
        await LinkRoleAsync(ExtraRoleId);
        await GrantAsync(ExtraRoleId, WhitelistMenuId(InstallSeedData.DemoViewerMenuPerms.Count));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateGuard("Demo").StartAsync(CancellationToken.None));

        Assert.Contains("system:user:list", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>超管等价全部权限，只要账号挂着超管角色就必须拒绝启动。</summary>
    [Fact]
    public async Task 共享账号授超管角色应拒绝启动()
    {
        await SeedAccountAsync();
        await SeedRoleAsync(SystemConstants.SuperAdminRoleId, SystemConstants.SuperAdminRoleKey);
        await LinkRoleAsync(SystemConstants.SuperAdminRoleId);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateGuard("Demo").StartAsync(CancellationToken.None));

        Assert.Contains("超级管理员", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>停用角色不参与会话装配，其授权不应算进红线判定（与 LoginUserStore 同口径）。</summary>
    [Fact]
    public async Task 停用角色的越界授权不计入()
    {
        await SeedAccountAsync();
        await LinkRoleAsync(InstallSeedData.DemoViewerRoleId);
        await GrantAsync(InstallSeedData.DemoViewerRoleId,
            Enumerable.Range(0, InstallSeedData.DemoViewerMenuPerms.Count).Select(WhitelistMenuId).ToArray());
        await SeedRoleAsync(ExtraRoleId, "auditor", SystemConstants.Disable);
        await LinkRoleAsync(ExtraRoleId);
        await GrantAsync(ExtraRoleId, WhitelistMenuId(InstallSeedData.DemoViewerMenuPerms.Count));

        await CreateGuard("Demo").StartAsync(CancellationToken.None);
    }

    /// <summary>模板里白名单菜单的起始主键（与 SchemaTemplatePath 的构造保持一致）。</summary>
    private const long WhitelistMenuIdBase = 1761900000000000100L;

    private static long WhitelistMenuId(int index) => WhitelistMenuIdBase + index;

    private static long ExtraRoleId => WhitelistMenuIdBase + 500;

    private async Task SeedAccountAsync()
    {
        await _fsql.Insert(new SysUser
        {
            UserId = SystemConstants.DemoAccountUserId,
            DeptId = InstallSeedData.DemoDeptId,
            UserName = InstallSeedData.DemoAccountUserName,
            NickName = "演示管理员",
            UserType = "sys_user",
            Password = "hash",
            Status = SystemConstants.Normal,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
    }

    private async Task SeedRoleAsync(long roleId, string roleKey, string status = SystemConstants.Normal)
    {
        await _fsql.Insert(new SysRole
        {
            RoleId = roleId,
            RoleName = $"守卫用例角色 {roleKey}",
            RoleKey = roleKey,
            RoleSort = 9,
            DataScope = "1",
            Status = status,
            DelFlag = "0",
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
    }

    private Task<int> GrantAsync(long roleId, params long[] menuIds) =>
        _fsql.Insert(menuIds.Select(menuId => new SysRoleMenu { RoleId = roleId, MenuId = menuId }))
            .ExecuteAffrowsAsync();

    private Task<int> LinkRoleAsync(long roleId) =>
        _fsql.Insert(new SysUserRole { UserId = SystemConstants.DemoAccountUserId, RoleId = roleId })
            .ExecuteAffrowsAsync();

    private async Task SeedAccountAndGrantsAsync(bool whitelistOnly)
    {
        await SeedAccountAsync();
        await LinkRoleAsync(InstallSeedData.DemoViewerRoleId);

        var menuIds = whitelistOnly
            ? Enumerable.Range(0, InstallSeedData.DemoViewerMenuPerms.Count).Select(WhitelistMenuId).ToArray()
            : [WhitelistMenuId(InstallSeedData.DemoViewerMenuPerms.Count)];
        await GrantAsync(InstallSeedData.DemoViewerRoleId, menuIds);
    }

    private DemoSiteGuardHostedService CreateGuard(string profile)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFreeSql>(_fsql);
        // provider 必须活得比守卫久：IServiceScopeFactory 内部持有根 provider，提前释放会让 CreateScope 失效
        _provider = services.BuildServiceProvider();
        var provider = _provider;

        return new DemoSiteGuardHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Deployment:Profile"] = profile
                })
                .Build(),
            NullLogger<DemoSiteGuardHostedService>.Instance);
    }

    private static SysMenu BuildMenu(long id, string perms) => new()
    {
        MenuId = id,
        ParentId = 0,
        MenuName = $"演示菜单 {perms}",
        OrderNum = 1,
        MenuType = "C",
        Path = "demo",
        Component = "demo/index",
        IsFrame = SystemConstants.No,
        IsCache = SystemConstants.No,
        Visible = "0",
        Status = SystemConstants.Normal,
        Perms = perms,
        Icon = "#",
        CreateDept = InstallSeedData.RootDeptId,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateTime = DateTime.UtcNow
    };

    public void Dispose()
    {
        _fsql.Dispose();
        _provider?.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }
}
