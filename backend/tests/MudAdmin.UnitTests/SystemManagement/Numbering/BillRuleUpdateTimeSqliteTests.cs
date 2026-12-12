using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Numbering;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Numbering;

/// <summary>
/// 逐列 Set 更新不会触发审计 AOP（只有实体写入路径才会），因此计数器取号与规则编辑
/// 必须在 Set 列表里显式写 update_time：计数器 update_time 即“最后发号时间”，
/// 规则列表的“更新时间”列也依赖它。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class BillRuleUpdateTimeSqliteTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 24, 2, 0, 0, TimeSpan.Zero);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-billrule-{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _clock = new(T0);
    private readonly IFreeSql _fsql;

    public BillRuleUpdateTimeSqliteTests()
    {
        SnowflakeId.Initialize();

        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        AuditAop.Register(_fsql, _clock);
        UtcAop.Register(_fsql);
        _fsql.CodeFirst.SyncStructure<SysBillRule>();
        _fsql.CodeFirst.SyncStructure<SysBillRuleSequence>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task 取号推进写入最后发号时间()
    {
        var repository = new SysBillRuleSequenceRepository(_fsql, _clock);
        await repository.AddAsync(new SysBillRuleSequence { RuleId = 7, CurrentValue = 0, CurrentPeriod = "" });

        _clock.Advance(TimeSpan.FromMinutes(5));
        var affected = await repository.TryAdvanceAsync(7, 0, "", 1, "20261124");

        Assert.Equal(1, affected);
        var sequence = await repository.GetAsync(7);
        Assert.NotNull(sequence);
        Assert.Equal(1, sequence!.CurrentValue);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, sequence.UpdateTime);
    }

    [Fact]
    public async Task 规则编辑刷新更新时间()
    {
        var rule = SysBillRule.Create("TEST", "测试规则", "business",
        [
            new BillCodeSegment { Kind = "literal", Value = "NO-" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "none" }
        ], "Y", null, "0", 0, null);
        var repository = new SysBillRuleRepository(_fsql, _clock);
        await repository.AddAsync(rule);

        _clock.Advance(TimeSpan.FromMinutes(5));
        rule.RuleName = "改名";
        Assert.True(await repository.UpdateAsync(rule));

        var loaded = await repository.GetAsync(rule.Id);
        Assert.NotNull(loaded);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, loaded!.UpdateTime);
    }
}
