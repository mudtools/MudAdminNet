using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;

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
