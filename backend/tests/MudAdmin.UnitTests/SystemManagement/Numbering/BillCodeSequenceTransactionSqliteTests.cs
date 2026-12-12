using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Numbering;

/// <summary>
/// 取号与业务写入同事务：业务事务回滚时计数器推进必须一起回滚（不产生号段空洞）。
/// 用 Sqlite + UnitOfWorkManager 的 scoped Orm 验证仓储在事务内推进、回滚后归零。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class BillCodeSequenceTransactionSqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-billtx-{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 24, 2, 0, 0, TimeSpan.Zero));
    private readonly IFreeSql _fsql;

    public BillCodeSequenceTransactionSqliteTests()
    {
        SnowflakeId.Initialize();

        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysBillRuleSequence>();
        AuditAop.Register(_fsql, _clock);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 事务回滚后计数器不前进()
    {
        await new SysBillRuleSequenceRepository(_fsql, _clock)
            .AddAsync(new SysBillRuleSequence { RuleId = 9, CurrentValue = 0, CurrentPeriod = "" });

        using (var uowm = new UnitOfWorkManager(_fsql))
        {
            using (var uow = uowm.Begin())
            {
                var scoped = new SysBillRuleSequenceRepository(uowm.Orm, _clock);
                Assert.Equal(1, await scoped.TryAdvanceAsync(9, 0, "", 1, "20261124"));
                Assert.Equal(1, (await scoped.GetAsync(9))!.CurrentValue);
                uow.Rollback();
            }
        }

        var after = await new SysBillRuleSequenceRepository(_fsql, _clock).GetAsync(9);
        Assert.NotNull(after);
        Assert.Equal(0, after!.CurrentValue);
        Assert.Equal("", after.CurrentPeriod);
    }
}
