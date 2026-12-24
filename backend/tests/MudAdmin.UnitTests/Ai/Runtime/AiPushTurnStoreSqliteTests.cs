using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.Ai.Runtime;

/// <summary>
/// Push 运行态存储测试（Sqlite 临时库）：登记幂等、信号 CAS 单飞、状态迁移、
/// 租约续期与过期回收（含并发续租后的行不被覆盖）。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiPushTurnStoreSqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_push_turn_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiPushTurnStore _store;

    public AiPushTurnStoreSqliteTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        // 与生产 FreeSqlConfigurator 同口径的全局逻辑删除过滤器
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure<SysAiPushTurn>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
        _store = new AiPushTurnStore(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task TryStart_重复登记归并既有行且不覆盖()
    {
        var first = NewRow(runId: 9001, sessionId: "s1");
        var second = NewRow(runId: 9001, sessionId: "s2");

        Assert.True(await _store.TryStartAsync(first));
        Assert.False(await _store.TryStartAsync(second));

        var row = await _store.FindByRunIdAsync(9001);
        Assert.NotNull(row);
        Assert.Equal("s1", row!.SessionId);
    }

    [Fact]
    public async Task TryApplyPreempt_仅规划中或执行中且无未消费载荷时生效()
    {
        await _store.TryStartAsync(NewRow(runId: 9002, status: SysAiPushTurn.StatusPlanning));
        await _store.MarkActiveAsync(9002, DateTime.UtcNow);
        await _store.TryStartAsync(NewRow(runId: 9003, status: SysAiPushTurn.StatusIdle));
        await _store.TryStartAsync(NewRow(runId: 9004, status: SysAiPushTurn.StatusStopping));

        var active = await _store.TryApplyPreemptAsync(9002, "{\"message\":\"聚焦成本\"}", DateTime.UtcNow);
        var repeat = await _store.TryApplyPreemptAsync(9002, "{\"message\":\"再次纠偏\"}", DateTime.UtcNow);
        var idle = await _store.TryApplyPreemptAsync(9003, "{\"message\":\"x\"}", DateTime.UtcNow);
        var stopping = await _store.TryApplyPreemptAsync(9004, "{\"message\":\"x\"}", DateTime.UtcNow);
        var missing = await _store.TryApplyPreemptAsync(404_004, "{\"message\":\"x\"}", DateTime.UtcNow);

        Assert.True(active.Applied);
        Assert.False(repeat.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, repeat.ErrorCode);
        Assert.False(idle.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, idle.ErrorCode);
        Assert.False(stopping.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, stopping.ErrorCode);
        Assert.False(missing.Applied);
        Assert.Equal(AiPushErrorCodes.NotFound, missing.ErrorCode);
    }

    [Fact]
    public async Task TryApplyStop_只推进一次且重复提交不再生效()
    {
        await _store.TryStartAsync(NewRow(runId: 9005, status: SysAiPushTurn.StatusPlanning));

        var first = await _store.TryApplyStopAsync(9005, AiPushStopModes.Graceful, DateTime.UtcNow);
        var second = await _store.TryApplyStopAsync(9005, AiPushStopModes.Immediate, DateTime.UtcNow);
        var missing = await _store.TryApplyStopAsync(404_005, AiPushStopModes.Graceful, DateTime.UtcNow);

        Assert.True(first.Applied);
        Assert.Equal(SysAiPushTurn.StatusStopping, first.Status);
        Assert.False(second.Applied);
        Assert.Equal(AiPushErrorCodes.NotRunning, second.ErrorCode);
        Assert.False(missing.Applied);
        Assert.Equal(AiPushErrorCodes.NotFound, missing.ErrorCode);

        var row = await _store.FindByRunIdAsync(9005);
        Assert.Equal(AiPushStopModes.Graceful, row!.StopMode);
    }

    [Fact]
    public async Task MarkActive_仅规划中可进入执行()
    {
        await _store.TryStartAsync(NewRow(runId: 9006, status: SysAiPushTurn.StatusPlanning));

        Assert.True(await _store.MarkActiveAsync(9006, DateTime.UtcNow));
        Assert.False(await _store.MarkActiveAsync(9006, DateTime.UtcNow));

        var row = await _store.FindByRunIdAsync(9006);
        Assert.Equal(SysAiPushTurn.StatusActive, row!.Status);
    }

    [Fact]
    public async Task ClearPreempt_清空待消费载荷且无载荷时幂等假()
    {
        await _store.TryStartAsync(NewRow(runId: 9007, status: SysAiPushTurn.StatusActive,
            preemptPayloadJson: "{\"message\":\"聚焦成本\"}"));

        Assert.True(await _store.ClearPreemptAsync(9007, DateTime.UtcNow));
        Assert.False(await _store.ClearPreemptAsync(9007, DateTime.UtcNow));
        Assert.Null((await _store.FindByRunIdAsync(9007))!.PreemptPayloadJson);
    }

    [Fact]
    public async Task Complete_非空闲归idle并清空信号与租约()
    {
        var now = DateTime.UtcNow;
        await _store.TryStartAsync(NewRow(runId: 9008, status: SysAiPushTurn.StatusActive,
            stopMode: AiPushStopModes.Graceful, leaseExpireAt: now.AddSeconds(120)));

        Assert.True(await _store.CompleteAsync(9008, now));
        Assert.False(await _store.CompleteAsync(9008, now));

        var row = await _store.FindByRunIdAsync(9008);
        Assert.Equal(SysAiPushTurn.StatusIdle, row!.Status);
        Assert.Null(row.StopMode);
        Assert.Null(row.LeaseExpireAt);
    }

    [Fact]
    public async Task RenewLease_仅规划中或执行中可续()
    {
        var now = DateTime.UtcNow;
        await _store.TryStartAsync(NewRow(runId: 9009, status: SysAiPushTurn.StatusPlanning));
        await _store.TryStartAsync(NewRow(runId: 9010, status: SysAiPushTurn.StatusIdle));

        Assert.True(await _store.RenewLeaseAsync(9009, now, 120));
        Assert.False(await _store.RenewLeaseAsync(9010, now, 120));

        var renewed = await _store.FindByRunIdAsync(9009);
        Assert.True(Math.Abs((renewed!.LeaseExpireAt!.Value - now.AddSeconds(120)).TotalMilliseconds) < 1);
    }

    [Fact]
    public async Task ReclaimExpiredLeases_只回收仍过期的行且不清并发续租后的行()
    {
        var now = DateTime.UtcNow;
        // 过期行：应被回收；未到期行与已续租到新租约的行：不动
        await _store.TryStartAsync(NewRow(runId: 9011, status: SysAiPushTurn.StatusActive,
            leaseExpireAt: now.AddMinutes(-1)));
        await _store.TryStartAsync(NewRow(runId: 9012, status: SysAiPushTurn.StatusPlanning,
            leaseExpireAt: now.AddMinutes(5)));
        await _store.TryStartAsync(NewRow(runId: 9013, status: SysAiPushTurn.StatusActive,
            leaseExpireAt: now.AddMinutes(-1)));
        await _store.RenewLeaseAsync(9013, now, 120);

        var reclaimed = await _store.ReclaimExpiredLeasesAsync(now, 100);

        Assert.Equal(1, reclaimed);
        var expired = await _store.FindByRunIdAsync(9011);
        Assert.Equal(SysAiPushTurn.StatusIdle, expired!.Status);
        Assert.Null(expired.LeaseExpireAt);
        var future = await _store.FindByRunIdAsync(9012);
        Assert.Equal(SysAiPushTurn.StatusPlanning, future!.Status);
        var renewed = await _store.FindByRunIdAsync(9013);
        Assert.Equal(SysAiPushTurn.StatusActive, renewed!.Status);
        Assert.True(Math.Abs((renewed.LeaseExpireAt!.Value - now.AddSeconds(120)).TotalMilliseconds) < 1);
    }

    [Fact]
    public async Task 运行闭环_登记后纠偏停止再收尾归idle()
    {
        var now = DateTime.UtcNow;
        await _store.TryStartAsync(NewRow(runId: 9014, sessionId: "s1", turnNo: 3));

        Assert.True((await _store.TryApplyPreemptAsync(9014, "{\"message\":\"请聚焦成本\"}", now)).Applied);
        Assert.True(await _store.MarkActiveAsync(9014, now));
        Assert.True(await _store.ClearPreemptAsync(9014, now));
        Assert.True((await _store.TryApplyStopAsync(9014, AiPushStopModes.Graceful, now)).Applied);
        Assert.True(await _store.CompleteAsync(9014, now));

        var row = await _store.FindByRunIdAsync(9014);
        Assert.Equal(SysAiPushTurn.StatusIdle, row!.Status);
        Assert.Null(row.PreemptPayloadJson);
        Assert.Null(row.StopMode);
        Assert.Null(row.LeaseExpireAt);
        Assert.Equal(3, row.TurnNo);
    }

    private static SysAiPushTurn NewRow(long runId, string sessionId = "s1", int turnNo = 1,
        string status = SysAiPushTurn.StatusPlanning, string? preemptPayloadJson = null,
        string? stopMode = null, DateTime? leaseExpireAt = null)
        => new()
        {
            Id = SnowflakeId.NextId(),
            RunId = runId,
            SessionId = sessionId,
            TurnNo = turnNo,
            Status = status,
            PreemptPayloadJson = preemptPayloadJson,
            StopMode = stopMode,
            LeaseExpireAt = leaseExpireAt
        };
}
