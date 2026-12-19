using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Identity.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 公网演示站点共享账号种子：白名单授权、随机初始密码与幂等性。
/// </summary>
public sealed class DemoViewerSeedTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-demo-viewer-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    /// <summary>共享账号/角色/授权所需的最小表集（进程内建一次），用例复制独立文件。</summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "demo_viewer_seed",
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
                Remark = "公网演示站点共享账号：白名单最小权限",
                CreateTime = now
            }).ExecuteAffrows();

            // 每个白名单权限码一条菜单，另加一条白名单外菜单用于"多不删"断言
            var menuId = 1761900000000000100L;
            foreach (var perms in InstallSeedData.DemoViewerMenuPerms)
            {
                fsql.Insert(BuildMenu(menuId++, perms)).ExecuteAffrows();
            }
            fsql.Insert(BuildMenu(menuId, "system:user:list")).ExecuteAffrows();
        }));

    public DemoViewerSeedTests()
    {
        File.Copy(SchemaTemplatePath.Value, _databasePath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
    }

    [Fact]
    public async Task 共享账号创建时返回随机初始密码且重复执行不再发放()
    {
        var seeder = CreateSeeder();

        var first = await seeder.SeedUsersAsync(_fsql, CancellationToken.None);
        Assert.Equal(3, first.CreatedCount);
        var credential = Assert.Single(first.Credentials);
        Assert.Equal(InstallSeedData.DemoAccountUserName, credential.UserName);
        Assert.Equal(InstallSeedData.DemoAccountPasswordLength, credential.Password.Length);
        Assert.DoesNotContain('0', credential.Password);
        Assert.DoesNotContain('O', credential.Password);
        Assert.DoesNotContain('1', credential.Password);

        var user = await _fsql.Select<SysUser>()
            .Where(item => item.UserId == SystemConstants.DemoAccountUserId)
            .FirstAsync();
        Assert.NotNull(user);
        Assert.True(new BcryptPasswordService().Verify(user!.Password!, credential.Password));
        Assert.Contains("演示", user.Remark ?? string.Empty);

        var second = await seeder.SeedUsersAsync(_fsql, CancellationToken.None);
        Assert.Equal(0, second.CreatedCount);
        Assert.Empty(second.Credentials);
    }

    [Fact]
    public async Task 固定密码演示账号照常创建并保留原密码()
    {
        var seeder = CreateSeeder();

        var result = await seeder.SeedUsersAsync(_fsql, CancellationToken.None);
        Assert.DoesNotContain(result.Credentials, item => item.UserName is "test" or "test1");

        var verifier = new BcryptPasswordService();
        foreach (var (id, roleId) in new[] { (1761100000000000003L, InstallSeedData.DeptScopeRoleId), (1761100000000000004L, InstallSeedData.SelfScopeRoleId) })
        {
            var user = await _fsql.Select<SysUser>().Where(item => item.UserId == id).FirstAsync();
            Assert.NotNull(user);
            Assert.True(verifier.Verify(user!.Password!, InstallSeedData.DemoUserPassword));
            Assert.True(await _fsql.Select<SysUserRole>()
                .Where(item => item.UserId == id && item.RoleId == roleId).AnyAsync());
        }
    }

    /// <summary>共享账号必须挂在演示数据归属部门（研发部门），否则 DataScope=4 只覆盖「演示部门」空子树，示例流程/文档对演示号不可见。</summary>
    [Fact]
    public async Task 共享账号挂在演示数据归属部门()
    {
        var seeder = CreateSeeder();

        await seeder.SeedUsersAsync(_fsql, CancellationToken.None);

        var demo = await _fsql.Select<SysUser>()
            .Where(item => item.UserId == SystemConstants.DemoAccountUserId)
            .FirstAsync();
        Assert.NotNull(demo);
        Assert.Equal(InstallSeedData.AdminDeptId, demo!.DeptId);
    }

    [Fact]
    public async Task 白名单授权缺则补多不删且重复执行幂等()
    {
        // 预置一条用户手工追加的越界授权，守卫语义要求"只补不删"
        await _fsql.Insert(new SysRoleMenu
        {
            RoleId = InstallSeedData.DemoViewerRoleId,
            MenuId = 1761900000000000100L + InstallSeedData.DemoViewerMenuPerms.Count
        }).ExecuteAffrowsAsync();

        var inserted = await DemoDataSeeder.SeedDemoViewerGrantsAsync(_fsql, CancellationToken.None);
        Assert.Equal(InstallSeedData.DemoViewerMenuPerms.Count, inserted);

        var grantedMenuIds = await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId);
        Assert.Equal(InstallSeedData.DemoViewerMenuPerms.Count + 1, grantedMenuIds.Count);
        Assert.Contains(1761900000000000100L + InstallSeedData.DemoViewerMenuPerms.Count, grantedMenuIds);

        var second = await DemoDataSeeder.SeedDemoViewerGrantsAsync(_fsql, CancellationToken.None);
        Assert.Equal(0, second);
        Assert.Equal(grantedMenuIds.Count, await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId).CountAsync());
    }

    [Fact]
    public async Task 角色未创建时授权写入安全跳过()
    {
        await _fsql.Delete<SysRole>()
            .Where(role => role.RoleId == InstallSeedData.DemoViewerRoleId)
            .ExecuteAffrowsAsync();

        var inserted = await DemoDataSeeder.SeedDemoViewerGrantsAsync(_fsql, CancellationToken.None);
        Assert.Equal(0, inserted);
        Assert.Equal(0, await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId).CountAsync());
    }

    /// <summary>白名单必须整体落在契约权限基线内（防止引用不存在的权限码造成"授了也调不动"）。</summary>
    [Fact]
    public void 白名单权限码全部存在于契约基线()
    {
        var baselinePath = Path.Combine(FindRepositoryRoot(), "backend", "tests", "MudAdmin.ContractTests",
            "Baselines", "permissions.baseline.json");
        Assert.True(File.Exists(baselinePath), $"权限基线不存在：{baselinePath}");

        using var document = JsonDocument.Parse(File.ReadAllText(baselinePath));
        var known = document.RootElement.GetProperty("actions").EnumerateObject()
            .SelectMany(action => action.Value.EnumerateArray())
            .Select(value => value.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        var missing = InstallSeedData.DemoViewerMenuPerms.Where(perms => !known.Contains(perms)).ToList();
        Assert.True(missing.Count == 0, $"白名单含基线外权限码：{string.Join("、", missing)}");
    }

    /// <summary>
    /// 写动作约束：白名单当前整体为只读集，不得出现任何增删改/导出/重置类动作尾段。
    /// 业务域作业入口（如请假发起）属跨域授权空气，不纳入；确需写演示须先另立管理端入口再追加。
    /// </summary>
    [Fact]
    public void 白名单不含高危动作权限()
    {
        var forbiddenSuffixes = new[]
        {
            ":add", ":remove", ":delete", ":edit", ":export", ":import", ":upload",
            ":resetPwd", ":forceLogout", ":status", ":publish", ":rollback", ":archive",
            ":set", ":manage", ":probe", ":trigger", ":pause", ":resume", ":code",
            ":cancel", ":transfer", ":claim", ":assign", ":grant", ":sync", ":unlock",
            ":reprocess", ":permission"
        };

        var violations = InstallSeedData.DemoViewerMenuPerms
            .Where(perms => forbiddenSuffixes.Any(suffix =>
                perms.EndsWith(suffix, StringComparison.Ordinal)))
            .ToList();
        Assert.True(violations.Count == 0, $"白名单出现高危动作权限：{string.Join("、", violations)}");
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

    private static DemoDataSeeder CreateSeeder()
    {
        var synchronizer = new ModuleSeedSynchronizer([], Options.Create(new SeedOptions()),
            NullLogger<ModuleSeedSynchronizer>.Instance);
        return new DemoDataSeeder(synchronizer, NullLogger<DemoDataSeeder>.Instance, new BcryptPasswordService());
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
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
