using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Install;

/// <summary>演示数据包：organizations/账号/示例单据规则的幂等写入与打标。</summary>
public sealed class DemoDataSeederTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-demo-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly DemoDataSeeder _seeder;

    public DemoDataSeederTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        // 与宿主一致：逻辑删除全局过滤器（演示数据被删除后重导入的用例依赖它）
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(typeof(SysDept), typeof(SysPost), typeof(SysRole), typeof(SysUser),
            typeof(SysUserRole), typeof(SysConfig), typeof(SysBillRule), typeof(SysBillRuleSequence));

        _seeder = new DemoDataSeeder(
            new ModuleSeedSynchronizer(Array.Empty<IInstallSeedContributor>(), Options.Create(new InstallOptions()),
                NullLogger<ModuleSeedSynchronizer>.Instance),
            NullLogger<DemoDataSeeder>.Instance);
    }

    [Fact]
    public async Task 导入演示组织与账号应幂等且写入标记()
    {
        var first = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var users = await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);
        await _seeder.MarkAppliedAsync(_fsql, true, CancellationToken.None);

        Assert.Equal(7, first.Depts);
        Assert.Equal(3, first.Posts);
        Assert.Equal(2, first.Roles);
        Assert.Equal(1, first.BillRules);
        Assert.Equal(2, users);

        var second = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var secondUsers = await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);

        Assert.Equal(new DemoDataSeeder.DemoOrganizationResult(0, 0, 0, 0), second);
        Assert.Equal(0, secondUsers);

        var flag = await _fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
            .FirstAsync(config => config.ConfigValue);
        Assert.Equal("true", flag);

        // 演示账号的角色关联不能重复
        var userRoles = await _fsql.Select<SysUserRole>()
            .Where(userRole => userRole.UserId == InstallSeedData.DemoUsers[0].Id)
            .CountAsync();
        Assert.Equal(1L, userRoles);
    }

    [Fact]
    public async Task 关闭演示时应写入false标记()
    {
        await _seeder.MarkAppliedAsync(_fsql, false, CancellationToken.None);

        var flag = await _fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
            .FirstAsync(config => config.ConfigValue);
        Assert.Equal("false", flag);

        // 关闭状态下不得写入任何演示组织数据
        Assert.Equal(0L, await _fsql.Select<SysDept>().CountAsync());
        Assert.Equal(0L, await _fsql.Select<SysUser>().CountAsync());
    }

    [Fact]
    public async Task 示例请假单据规则应存在且可渲染单号()
    {
        await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);

        var rule = await _fsql.Select<SysBillRule>()
            .Where(item => item.RuleCode == InstallSeedCatalog.DemoLeaveBillRuleCode)
            .FirstAsync();
        Assert.NotNull(rule);
        Assert.Equal(SystemConstants.Normal, rule!.Status);
        Assert.True(rule.IsUnique);

        var code = rule.Template.Render(1, null,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
        Assert.Equal("QJ202612010001", code);

        // 只有规则没有计数器时取号会报「计数器缺失」，两者的初始化必须一起完成
        var sequence = await _fsql.Select<SysBillRuleSequence>()
            .Where(item => item.RuleId == rule.Id)
            .FirstAsync();
        Assert.NotNull(sequence);
        Assert.Equal(rule.Template.Start - rule.Template.Step, sequence!.CurrentValue);
    }

    [Fact]
    public async Task 演示行被逻辑删除后重新导入应恢复()
    {
        await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);

        var deptId = InstallSeedData.Depts.First(dept => dept.Demo).Id;
        var postId = InstallSeedData.Posts.First(post => post.Demo).Id;
        var roleId = InstallSeedData.ExtraRoles[0].Id;
        var userId = InstallSeedData.DemoUsers[0].Id;

        // 模拟用户在管理端删除演示数据（均为逻辑删除，del_flag=1）
        await _fsql.Update<SysDept>().DisableGlobalFilter().Set(dept => dept.DelFlag, "1")
            .Where(dept => dept.DeptId == deptId).ExecuteAffrowsAsync();
        await _fsql.Update<SysPost>().DisableGlobalFilter().Set(post => post.DelFlag, "1")
            .Where(post => post.PostId == postId).ExecuteAffrowsAsync();
        await _fsql.Update<SysRole>().DisableGlobalFilter().Set(role => role.DelFlag, "1")
            .Where(role => role.RoleId == roleId).ExecuteAffrowsAsync();
        await _fsql.Update<SysUser>().DisableGlobalFilter().Set(user => user.DelFlag, "1")
            .Where(user => user.UserId == userId).ExecuteAffrowsAsync();
        await _fsql.Update<SysBillRule>().DisableGlobalFilter().Set(rule => rule.DelFlag, "1")
            .Where(rule => rule.Id == InstallSeedData.DemoLeaveBillRuleId).ExecuteAffrowsAsync();

        // 再次显式导入：应恢复删除的演示行，而不是固定主键重复插入
        var second = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var secondUsers = await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);

        Assert.Equal(1, second.Depts);
        Assert.Equal(1, second.Posts);
        Assert.Equal(1, second.Roles);
        Assert.Equal(1, second.BillRules);
        Assert.Equal(1, secondUsers);

        Assert.Equal("0", (await _fsql.Select<SysDept>().Where(dept => dept.DeptId == deptId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysPost>().Where(post => post.PostId == postId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysRole>().Where(role => role.RoleId == roleId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysUser>().Where(user => user.UserId == userId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysBillRule>()
            .Where(rule => rule.Id == InstallSeedData.DemoLeaveBillRuleId).FirstAsync())!.DelFlag);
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
