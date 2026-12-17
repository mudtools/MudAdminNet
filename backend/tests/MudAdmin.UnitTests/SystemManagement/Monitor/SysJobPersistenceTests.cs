using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.Scheduling;
using MudAdmin.Testing;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.SystemManagement.Monitor;

/// <summary>
/// sys_job 定义持久化与执行端定义源测试（SQLite 临时库）：
/// CodeFirst 建表、雪花主键落库、字段往返、名称唯一查询、物理删除，
/// 以及 CustomJobDefinitionSource 快照的字段映射与创建时间倒序。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysJobPersistenceTests : IAsyncLifetime
{
    private static readonly DateTime Earlier = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = new(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_sysjob_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;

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
        _raw.CodeFirst.SyncStructure(typeof(SysJob));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    [Fact]
    public async Task 定义应完整落库并可按主键取回()
    {
        var repository = new SysJobRepository(_raw);
        var entity = SysJob.Create(1761900000000000001, "每日清理", "demoJobClean", "cron",
            "0 0 3 * * ?", null, "{\"days\":7}", 2, 30, "清理过期数据", true);

        await repository.AddAsync(entity);

        var loaded = await repository.GetAsync(entity.JobId);
        Assert.NotNull(loaded);
        Assert.Equal("custom-1761900000000000001", loaded!.JobKey);
        Assert.Equal("每日清理", loaded.JobName);
        Assert.Equal("demoJobClean", loaded.ExecutorName);
        Assert.Equal(SysJob.CustomGroupName, loaded.JobGroup);
        Assert.Equal("0 0 3 * * ?", loaded.CronExpression);
        Assert.Equal("{\"days\":7}", loaded.JobParams);
        Assert.Equal(2, loaded.MaxRetryTimes);
        Assert.Equal(30, loaded.RetryInterval);
        Assert.True(loaded.Paused);
        Assert.Empty(loaded.DomainEvents);
    }

    [Fact]
    public async Task 重名校验应命中并支持排除自身()
    {
        var repository = new SysJobRepository(_raw);
        await repository.AddAsync(SysJob.Create(1761900000000000002, "日志归档", "demoJobClean", "manual",
            null, null, null, null, null, null, false));

        Assert.True(await repository.ExistsByNameAsync("日志归档", null));
        Assert.False(await repository.ExistsByNameAsync("日志归档", 1761900000000000002));
        Assert.False(await repository.ExistsByNameAsync("不存在的任务", null));
    }

    [Fact]
    public async Task 更新与物理删除应按受影响行数返回()
    {
        var repository = new SysJobRepository(_raw);
        var entity = SysJob.Create(1761900000000000003, "待办提醒", "demoJobClean", "interval",
            null, 600, null, null, null, null, false);
        await repository.AddAsync(entity);

        entity.UpdateDetails("待办提醒改期", "interval", null, 1800, null, null, null, null, true);
        Assert.True(await repository.UpdateAsync(entity));
        Assert.True((await repository.GetAsync(entity.JobId))!.Paused);
        Assert.Equal(1800, (await repository.GetAsync(entity.JobId))!.IntervalSeconds);

        Assert.True(await repository.DeleteAsync(entity.JobId));
        Assert.Null(await repository.GetAsync(entity.JobId));
        Assert.False(await repository.DeleteAsync(entity.JobId));
    }

    [Fact]
    public async Task 定义源应输出完整快照并按创建时间倒序()
    {
        var repository = new SysJobRepository(_raw);
        var older = SysJob.Create(1761900000000000004, "旧任务", "demoJobClean", "cron",
            "0 0 2 * * ?", null, null, null, null, null, false);
        var newer = SysJob.Create(1761900000000000005, "新任务", "docRecycleCleanup", "interval",
            null, 900, "{\"days\":3}", 3, 60, "回收文档", true);
        await repository.AddAsync(older);
        await repository.AddAsync(newer);
        await _raw.Update<SysJob>().Set(a => a.CreateTime, Earlier)
            .Where(a => a.JobId == older.JobId).ExecuteAffrowsAsync();
        await _raw.Update<SysJob>().Set(a => a.CreateTime, Later)
            .Where(a => a.JobId == newer.JobId).ExecuteAffrowsAsync();

        var snapshots = await new CustomJobDefinitionSource(_raw).LoadAllAsync();

        Assert.Equal(2, snapshots.Count);
        Assert.Equal(newer.JobId, snapshots[0].JobId);
        Assert.Equal(older.JobId, snapshots[1].JobId);
        var snapshot = snapshots[0];
        Assert.Equal(newer.JobKey, snapshot.JobKey);
        Assert.Equal(newer.JobName, snapshot.JobName);
        Assert.Equal(newer.ExecutorName, snapshot.ExecutorName);
        Assert.Equal(newer.TriggerType, snapshot.TriggerType);
        Assert.Equal(newer.CronExpression, snapshot.CronExpression);
        Assert.Equal(newer.IntervalSeconds, snapshot.IntervalSeconds);
        Assert.Equal(newer.JobParams, snapshot.JobParams);
        Assert.Equal(newer.MaxRetryTimes, snapshot.MaxRetryTimes);
        Assert.Equal(newer.RetryInterval, snapshot.RetryInterval);
        Assert.Equal(newer.Paused, snapshot.Paused);
    }
}
