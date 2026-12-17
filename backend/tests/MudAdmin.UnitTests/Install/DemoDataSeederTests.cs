using FreeSql;
using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests.Install;

/// <summary>演示数据包：organizations/账号/示例单据规则的幂等写入与打标。</summary>
public sealed class DemoDataSeederTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-demo-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly DemoDataSeeder _seeder;

    private static readonly IPasswordVerifier PasswordVerifier = CreatePasswordVerifier();

    private static IPasswordVerifier CreatePasswordVerifier()
    {
        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Hash(Arg.Any<string>()).Returns(call => "hashed:" + call.Arg<string>());
        return verifier;
    }

    /// <summary>
    /// 全量核心实体建表模板（进程内只建一次）：<c>SyncStructure(ConfiguredTypes)</c> 每用例重建数十张表，
    /// 是该套件的主要固定开销；用例复制独立文件，种子写入仍由用例内的被测代码执行。
    /// </summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "demo_data_seeder",
        fsql =>
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
            fsql.CodeFirst.SyncStructure(FreeSqlEntityMappings.ConfiguredTypes.ToArray());
        }));

    public DemoDataSeederTests()
    {
        File.Copy(SchemaTemplatePath.Value, _databasePath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        // 与宿主一致：逻辑删除全局过滤器（演示数据被删除后重导入的用例依赖它）
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");

        _seeder = new DemoDataSeeder(
            new ModuleSeedSynchronizer(Array.Empty<IInstallSeedContributor>(), Options.Create(new SeedOptions()),
                NullLogger<ModuleSeedSynchronizer>.Instance),
            NullLogger<DemoDataSeeder>.Instance, PasswordVerifier);
    }

    [Fact]
    public async Task 导入演示组织与账号应幂等且写入标记()
    {
        var first = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var users = await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);
        await DemoDataSeeder.MarkAppliedAsync(_fsql, true, CancellationToken.None);

        Assert.Equal(8, first.Depts);
        Assert.Equal(3, first.Posts);
        Assert.Equal(3, first.Roles);
        Assert.Equal(1, first.BillRules);
        Assert.Equal(3, users.CreatedCount);
        Assert.Single(users.Credentials);
        Assert.Equal(InstallSeedData.DemoAccountUserName, users.Credentials[0].UserName);

        var second = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var secondUsers = await _seeder.SeedUsersAsync(_fsql, CancellationToken.None);

        Assert.Equal(new DemoDataSeeder.DemoOrganizationResult(0, 0, 0, 0), second);
        Assert.Equal(0, secondUsers.CreatedCount);
        Assert.Empty(secondUsers.Credentials);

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
        await DemoDataSeeder.MarkAppliedAsync(_fsql, false, CancellationToken.None);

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
        // 只删除了 test，恢复后只有 1 条新建记录；共享账号未删除故不再发放凭据
        Assert.Equal(1, secondUsers.CreatedCount);
        Assert.Empty(secondUsers.Credentials);

        Assert.Equal("0", (await _fsql.Select<SysDept>().Where(dept => dept.DeptId == deptId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysPost>().Where(post => post.PostId == postId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysRole>().Where(role => role.RoleId == roleId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysUser>().Where(user => user.UserId == userId).FirstAsync())!.DelFlag);
        Assert.Equal("0", (await _fsql.Select<SysBillRule>()
            .Where(rule => rule.Id == InstallSeedData.DemoLeaveBillRuleId).FirstAsync())!.DelFlag);
    }

    [Fact]
    public async Task 完整导入应同时写入核心菜单与演示账号并幂等()
    {
        var first = await _seeder.SeedAsync(_fsql, "demo", CancellationToken.None);
        var second = await _seeder.SeedAsync(_fsql, "demo", CancellationToken.None);

        Assert.False(first.AlreadyInstalled);
        Assert.Equal(3, first.Users);
        Assert.Contains(first.Messages,
            message => message.Contains("共享账号", StringComparison.Ordinal)
                       && message.Contains("仅本次展示", StringComparison.Ordinal));
        Assert.True(first.Menus > 0);
        Assert.True(second.AlreadyInstalled);
        Assert.Equal(0, second.Users);
        Assert.DoesNotContain(second.Messages, message => message.Contains("初始密码", StringComparison.Ordinal));
        Assert.Equal(3L, await _fsql.Select<SysUser>()
            .Where(user => InstallSeedData.DemoUsers.Any(demo => demo.Id == user.UserId))
            .CountAsync());
    }

    [Fact]
    public async Task 并发导入应串行执行且只有首次真正写入账号()
    {
        var results = await Task.WhenAll(
            _seeder.SeedAsync(_fsql, "demo", CancellationToken.None),
            _seeder.SeedAsync(_fsql, "demo", CancellationToken.None));

        Assert.Single(results, result => !result.AlreadyInstalled);
        Assert.Equal(3, results.Single(result => !result.AlreadyInstalled).Users);
        Assert.Equal(0, results.Single(result => result.AlreadyInstalled).Users);
    }

    [Fact]
    public async Task 只补建缺失计数器时也应计入导入统计()
    {
        await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);
        var rule = await _fsql.Select<SysBillRule>()
            .Where(item => item.Id == InstallSeedData.DemoLeaveBillRuleId)
            .FirstAsync();
        Assert.NotNull(rule);
        await _fsql.Delete<SysBillRuleSequence>().Where(item => item.RuleId == rule!.Id).ExecuteAffrowsAsync();

        var result = await _seeder.SeedOrganizationAsync(_fsql, CancellationToken.None);

        Assert.Equal(1, result.BillRules);
        Assert.NotNull(await _fsql.Select<SysBillRuleSequence>()
            .Where(item => item.RuleId == rule.Id)
            .FirstAsync());
    }

    [Fact]
    public async Task 模块种子失败时不得创建演示账号或写入成功标记()
    {
        var seeder = new DemoDataSeeder(
            new ModuleSeedSynchronizer([new FailingContributor()], Options.Create(new SeedOptions()),
                NullLogger<ModuleSeedSynchronizer>.Instance),
            NullLogger<DemoDataSeeder>.Instance, PasswordVerifier);
        using var _ = seeder;

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            seeder.SeedAsync(_fsql, "demo", CancellationToken.None));

        Assert.Contains("模块种子失败", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await _fsql.Select<SysUser>()
            .Where(user => InstallSeedData.DemoUsers.Any(demo => demo.Id == user.UserId))
            .CountAsync());
        Assert.Null(await _fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
            .FirstAsync(config => config.ConfigValue));
    }

    [Fact]
    public async Task 补装服务在种子失败时应回滚且不得提交()
    {
        var seeder = new DemoDataSeeder(
            new ModuleSeedSynchronizer([new FailingContributor()], Options.Create(new SeedOptions()),
                NullLogger<ModuleSeedSynchronizer>.Instance),
            NullLogger<DemoDataSeeder>.Instance, PasswordVerifier);
        using var _ = seeder;
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var service = new DemoDataService(seeder, _fsql, unitOfWork);

        await Assert.ThrowsAsync<ServiceException>(() => service.ImportAsync(CancellationToken.None));

        await unitOfWork.Received(1).BeginAsync(CancellationToken.None);
        await unitOfWork.Received(1).RollbackAsync(CancellationToken.None);
        await unitOfWork.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 补装闸门应覆盖到事务提交完成()
    {
        var firstCommitEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondCommitEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitCount = 0;
        var unitOfWork = Substitute.For<IUnitOfWork>();
        unitOfWork.CommitAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref commitCount) == 1)
            {
                firstCommitEntered.SetResult();
                return releaseFirstCommit.Task;
            }

            secondCommitEntered.SetResult();
            return Task.CompletedTask;
        });
        var firstService = new DemoDataService(_seeder, _fsql, unitOfWork);
        var secondService = new DemoDataService(_seeder, _fsql, unitOfWork);

        var first = firstService.ImportAsync(CancellationToken.None);
        await firstCommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = secondService.ImportAsync(CancellationToken.None);

        using var timeoutSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var early = await Task.WhenAny(secondCommitEntered.Task, Task.Delay(100, timeoutSource.Token));
        Assert.NotSame(secondCommitEntered.Task, early);

        releaseFirstCommit.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(2, commitCount);
    }

    [Fact]
    public async Task 补装服务真实事务应回滚已写入的模块数据()
    {
        var seeder = new DemoDataSeeder(
            new ModuleSeedSynchronizer([new WriteThenFailContributor()], Options.Create(new SeedOptions()),
                NullLogger<ModuleSeedSynchronizer>.Instance),
            NullLogger<DemoDataSeeder>.Instance, PasswordVerifier);
        using var _ = seeder;
        var unitOfWorkManager = new UnitOfWorkManager(_fsql);
        using var unitOfWork = new FreeSqlUnitOfWork(unitOfWorkManager, new AggregateEventRegistry(),
            new DomainEventOutboxWriter(unitOfWorkManager.Orm),
            new DomainEventOutboxDispatcher(unitOfWorkManager.Orm, Substitute.For<IPublisher>(),
                Options.Create(new DomainEventOutboxOptions()),
                NullLogger<DomainEventOutboxDispatcher>.Instance),
            NullLogger<FreeSqlUnitOfWork>.Instance);
        var service = new DemoDataService(seeder, unitOfWorkManager.Orm, unitOfWork);

        await Assert.ThrowsAsync<ServiceException>(() => service.ImportAsync(CancellationToken.None));

        Assert.Null(await _fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == "rollback-probe")
            .FirstAsync(config => config.ConfigValue));
    }

    private sealed class WriteThenFailContributor : IInstallSeedContributor
    {
        public string ModuleName => "Core";

        public int Order => 1;

        public ModuleSeedData GetSeedData() => new([], [], [], [], []);

        public async Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        {
            await seed.InsertAsync([
                new SysConfig
                {
                    ConfigId = 1999999999999999999L,
                    ConfigName = "回滚探针",
                    ConfigKey = "rollback-probe",
                    ConfigValue = "written",
                    ConfigType = SystemConstants.Yes,
                    CreateTime = DateTime.UtcNow
                }
            ], cancellationToken);
            throw new InvalidOperationException("模块写入后失败");
        }
    }

    private sealed class FailingContributor : IInstallSeedContributor
    {
        public string ModuleName => "Core";

        public int Order => 1;

        public ModuleSeedData GetSeedData() => new([], [], [], [], []);

        public Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
            => Task.FromException<string?>(new InvalidOperationException("模块种子失败"));
    }

    public void Dispose()
    {
        _seeder.Dispose();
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
