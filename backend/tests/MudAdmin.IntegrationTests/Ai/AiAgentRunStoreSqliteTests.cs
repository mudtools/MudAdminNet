using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;

using Xunit.Abstractions;
using MudAdmin.Domain.AI;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 自动运行记录存储（免装数据库）：Sqlite 临时库承载 sys_ai_agent_run / sys_job 真实映射，
/// 覆盖幂等入队、CAS 领取、租约续期与回收、终态不可逆、取消语义、投递状态与列表过滤。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiAgentRunStoreSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_agent_run_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IAiAgentRunStore _store = null!;
    private IFreeSql _fsql = null!;

    public AiAgentRunStoreSqliteTests(ITestOutputHelper output) => _output = output;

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
        services.AddMudAdminInfrastructure(configuration);

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiAgentRun>();
        _fsql.CodeFirst.SyncStructure<SysJob>();
        _store = _provider.GetRequiredService<IAiAgentRunStore>();

        _fsql.Insert(new SysJob { JobId = 100, JobKey = "custom-100", JobName = "每日巡检", ExecutorName = "aiAgentRun" })
            .ExecuteAffrows();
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
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 同一幂等键重复入队只成功一次()
    {
        var create = NewCreate("100:20261216010203");

        Assert.True(await _store.TryInsertPendingAsync(create));
        Assert.False(await _store.TryInsertPendingAsync(create));

        var stored = await _store.FindByRunKeyAsync(create.RunKey);
        Assert.NotNull(stored);
        Assert.Equal(SysAiAgentRun.StatusPending, stored!.Status);
        Assert.Equal(0, stored.Attempts);
    }

    [Fact]
    public async Task 并发插入同一幂等键只有一个成功()
    {
        var create = NewCreate("100:20261216010204");

        var results = new bool[16];
        Parallel.For(0, results.Length, index => results[index] = _store.TryInsertPendingAsync(create).GetAwaiter().GetResult());

        Assert.Single(results, static item => item);
        var count = await _fsql.Select<SysAiAgentRun>().Where(a => a.RunKey == create.RunKey).CountAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task 拾取延迟未到的记录不会被领取()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010205"));

        var now = DateTime.UtcNow;
        // 刚写入的记录 CreateTime > readyBefore，必须保持 Pending
        var claimed = await _store.TakePendingAsync(now, pickupDelaySeconds: 60, leaseSeconds: 60, limit: 10);

        Assert.Empty(claimed);
        var row = await _store.FindByRunKeyAsync("100:20261216010205");
        Assert.Equal(SysAiAgentRun.StatusPending, row!.Status);
    }

    [Fact]
    public async Task CAS领取后重复领取不再命中且尝试次数递增()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010206"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);

        var first = await _store.TakePendingAsync(now, pickupDelaySeconds: 1, leaseSeconds: 60, limit: 10);
        var second = await _store.TakePendingAsync(now.AddSeconds(1), pickupDelaySeconds: 1, leaseSeconds: 60, limit: 10);

        var run = Assert.Single(first);
        Assert.Equal(SysAiAgentRun.StatusRunning, run.Status);
        Assert.Equal(1, run.Attempts);
        Assert.NotNull(run.LeaseExpireAt);
        Assert.NotNull(run.StartedAt);
        Assert.Empty(second);
    }

    [Fact]
    public async Task 多实例并发领取同一行只有一个成功()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010207"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);

        var all = new List<AiAgentRunSnapshot>();
        await Parallel.ForEachAsync(Enumerable.Range(0, 8), new ParallelOptions { MaxDegreeOfParallelism = 8 },
            async (index, ct) =>
            {
                var claimed = await _store.TakePendingAsync(now.AddSeconds(index), pickupDelaySeconds: 1,
                    leaseSeconds: 60, limit: 10, ct);
                lock (all)
                {
                    all.AddRange(claimed);
                }
            });

        var single = Assert.Single(all);
        Assert.Equal(1, single.Attempts);
    }

    [Fact]
    public async Task 续租仅对运行中记录生效()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010208"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        Assert.True(await _store.RenewLeaseAsync(run.Id, run.Attempts, now.AddSeconds(30), 60));

        var pending = await _store.FindByIdAsync(run.Id);
        Assert.True(pending!.LeaseExpireAt > now);

        // 非 Running（已取消）后不得再续租
        Assert.True(await _store.CancelAsync(run.Id, now.AddSeconds(40)));
        Assert.False(await _store.RenewLeaseAsync(run.Id, run.Attempts, now.AddSeconds(50), 60));
    }

    [Fact]
    public async Task 续租与回收应校验持有轮次与租约过期()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010219"));
        var now = DateTime.UtcNow.AddSeconds(300);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        // 轮次不符（旧持有者）或租约未过期时不得回收
        Assert.False(await _store.RenewLeaseAsync(run.Id, run.Attempts + 1, now.AddSeconds(10), 60));
        Assert.False(await _store.ReclaimExpiredLeaseAsync(run.Id, retryOnFailure: false,
            maxAttempts: 3, now.AddSeconds(30)));

        // 租约未过期可续租；过期后不得续租，但可回收
        Assert.True(await _store.RenewLeaseAsync(run.Id, run.Attempts, now.AddSeconds(30), 60));
        Assert.False(await _store.RenewLeaseAsync(run.Id, run.Attempts, now.AddSeconds(120), 60));
        Assert.True(await _store.ReclaimExpiredLeaseAsync(run.Id, retryOnFailure: true,
            maxAttempts: 3, now.AddSeconds(120)));

        // 回收回 Pending 并被重新领取后 attempts 递增，旧持有者续租必须失败
        var retaken = Assert.Single(await _store.TakePendingAsync(now.AddSeconds(121), 1, 60, 10));
        Assert.Equal(2, retaken.Attempts);
        Assert.False(await _store.RenewLeaseAsync(run.Id, run.Attempts, now.AddSeconds(130), 60));
        Assert.True(await _store.RenewLeaseAsync(run.Id, retaken.Attempts, now.AddSeconds(130), 60));
    }

    [Fact]
    public async Task 超时租约回收按重试策略回到待运行或转失败()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010209"));
        var now = DateTime.UtcNow.AddSeconds(300);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        // 先列出过期租约（由调用方逐行裁决），再按本任务策略回收：允许重试且未超上限 → 回到 Pending 等待重领
        var expiredAt = now.AddSeconds(400);
        var expired = Assert.Single(await _store.ListExpiredLeasesAsync(expiredAt, 10));
        Assert.Equal(run.Id, expired.Id);
        Assert.True(await _store.ReclaimExpiredLeaseAsync(expired.Id, retryOnFailure: true,
            maxAttempts: 3, expiredAt));
        var retried = await _store.FindByIdAsync(run.Id);
        Assert.Equal(SysAiAgentRun.StatusPending, retried!.Status);
        Assert.Null(retried.LeaseExpireAt);

        // 重新领取把 attempts 推到 2，再次超时且不允许重试 → 直接失败
        var rerun = Assert.Single(await _store.TakePendingAsync(now.AddSeconds(401), 1, 60, 10));
        Assert.Equal(2, rerun.Attempts);
        Assert.True(await _store.ReclaimExpiredLeaseAsync(rerun.Id, retryOnFailure: false,
            maxAttempts: 3, now.AddSeconds(800)));

        var failed = await _store.FindByIdAsync(run.Id);
        Assert.Equal(SysAiAgentRun.StatusFailed, failed!.Status);
        Assert.Equal(AiAgentRunErrorCodes.Interrupted, failed.ErrorCode);
    }

    [Fact]
    public async Task 达到最大尝试次数的回收直接转失败()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010210"));
        var now = DateTime.UtcNow.AddSeconds(300);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        var expired = Assert.Single(await _store.ListExpiredLeasesAsync(now.AddSeconds(400), 10));
        Assert.True(await _store.ReclaimExpiredLeaseAsync(expired.Id, retryOnFailure: true,
            maxAttempts: 1, now.AddSeconds(400)));

        var failed = await _store.FindByIdAsync(run.Id);
        Assert.Equal(SysAiAgentRun.StatusFailed, failed!.Status);
        Assert.Equal(AiAgentRunErrorCodes.Interrupted, failed.ErrorCode);
    }

    [Fact]
    public async Task 终态记录不可再迁移()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010211"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        Assert.True(await _store.SetFinishedAsync(run.Id, SysAiAgentRun.StatusSucceeded, null, null,
            "完成摘要", now.AddSeconds(10)));
        // 终态后再写失败/取消都必须被拒
        Assert.False(await _store.SetFinishedAsync(run.Id, SysAiAgentRun.StatusFailed,
            AiAgentRunErrorCodes.ModelFailed, "迟到结果", null, now.AddSeconds(20)));
        Assert.False(await _store.CancelAsync(run.Id, now.AddSeconds(30)));

        var row = await _store.FindByIdAsync(run.Id);
        Assert.Equal(SysAiAgentRun.StatusSucceeded, row!.Status);
        Assert.Equal("完成摘要", row.ResultSummary);
        Assert.Null(row.ErrorCode);
    }

    [Fact]
    public async Task 进度更新仅对运行中记录生效()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010212"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        Assert.True(await _store.UpdateProgressAsync(run.Id, 3, 1200, now.AddSeconds(5), agentVersionId: 9));
        var progress = await _store.FindByIdAsync(run.Id);
        Assert.Equal(3, progress!.UsedTurns);
        Assert.Equal(1200, progress.UsedTokens);
        Assert.Equal(9, progress.AgentVersionId);

        Assert.True(await _store.SetFinishedAsync(run.Id, SysAiAgentRun.StatusSucceeded, null, null, null,
            now.AddSeconds(10)));
        Assert.False(await _store.UpdateProgressAsync(run.Id, 99, 9999, now.AddSeconds(20)));
        var finished = await _store.FindByIdAsync(run.Id);
        Assert.Equal(3, finished!.UsedTurns);
    }

    [Fact]
    public async Task 投递状态回写不改变运行终态()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010213"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));
        Assert.True(await _store.SetFinishedAsync(run.Id, SysAiAgentRun.StatusSucceeded, null, null, "ok",
            now.AddSeconds(10)));

        Assert.True(await _store.MarkDeliveryAsync(run.Id, SysAiAgentRun.DeliveryFailed));
        var row = await _store.FindByIdAsync(run.Id);
        Assert.Equal(SysAiAgentRun.DeliveryFailed, row!.DeliveryStatus);
        Assert.Equal(SysAiAgentRun.StatusSucceeded, row.Status);
    }

    [Fact]
    public async Task 只有待运行与运行中可被取消()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010214"));
        var pending = (await _store.FindByRunKeyAsync("100:20261216010214"))!;
        Assert.True(await _store.CancelAsync(pending.Id, DateTime.UtcNow));

        await _store.TryInsertPendingAsync(NewCreate("100:20261216010215"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var running = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));
        Assert.True(await _store.CancelAsync(running.Id, now.AddSeconds(5)));

        Assert.False(await _store.CancelAsync(running.Id, now.AddSeconds(6)));
        Assert.Equal(SysAiAgentRun.StatusCancelled,
            (await _store.FindByIdAsync(running.Id))!.Status);
    }

    [Fact]
    public async Task 列表按任务状态归属人与时间区间过滤并倒序返回()
    {
        var now = new DateTime(2026, 12, 16, 1, 0, 0, DateTimeKind.Utc);
        await InsertRunDirectly(1, "100:20261216010000", ownerUserId: 1,
            status: SysAiAgentRun.StatusSucceeded, createTime: now.AddMinutes(-30));
        await InsertRunDirectly(2, "100:20261216020000", ownerUserId: 2,
            status: SysAiAgentRun.StatusFailed, createTime: now.AddMinutes(-20));
        await InsertRunDirectly(3, "100:20261216030000", ownerUserId: 1,
            status: SysAiAgentRun.StatusRunning, createTime: now.AddMinutes(-10));

        var byStatus = await _store.ListAsync(new AiAgentRunListFilter(
            Status: SysAiAgentRun.StatusFailed, PageNum: 1, PageSize: 20));
        Assert.Equal([2L], byStatus.Rows.Select(static row => row.Id).ToArray());
        Assert.Equal("每日巡检", byStatus.Rows.First().JobName);

        var byOwner = await _store.ListAsync(new AiAgentRunListFilter(
            OwnerUserId: 1, PageNum: 1, PageSize: 20));
        Assert.Equal([3L, 1L], byOwner.Rows.Select(static row => row.Id).ToArray());

        // 半开区间 [begin, end)：end 等于记录时刻时不含该记录
        var byRange = await _store.ListAsync(new AiAgentRunListFilter(
            BeginUtc: now.AddMinutes(-25), EndExclusiveUtc: now.AddMinutes(-10), PageNum: 1, PageSize: 20));
        Assert.Equal([2L], byRange.Rows.Select(static row => row.Id).ToArray());

        var paged = await _store.ListAsync(new AiAgentRunListFilter(PageNum: 1, PageSize: 2));
        Assert.Equal(3, paged.Total);
        Assert.Equal(2, paged.Rows.Count);
    }

    [Fact]
    public async Task 详情快照携带任务名与终态信息()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010216"));
        var run = (await _store.FindByRunKeyAsync("100:20261216010216"))!;

        var details = await _store.GetDetailsAsync(run.Id);

        Assert.NotNull(details);
        Assert.Equal("每日巡检", details!.JobName);
        Assert.Equal(run.RunKey, details.RunKey);
        Assert.Equal(SysAiAgentRun.StatusPending, details.Status);
    }

    [Fact]
    public async Task 进度更新携带工具调用轨迹并进入详情()
    {
        await _store.TryInsertPendingAsync(NewCreate("100:20261216010217"));
        // 记录由数据库在插入时刻写入 CreateTime；把「当前」推到未来以满足拾取延迟
        var now = DateTime.UtcNow.AddSeconds(120);
        var run = Assert.Single(await _store.TakePendingAsync(now, 1, 60, 10));

        var traces = new List<AiToolCallTrace>
        {
            new("查询订单", "命中 3 条", 80),
            new("汇总结果", "ok", 15)
        };
        Assert.True(await _store.UpdateProgressAsync(run.Id, 2, 900, now.AddSeconds(5),
            agentVersionId: 9, toolCalls: traces));

        var details = await _store.GetDetailsAsync(run.Id);
        Assert.NotNull(details);
        Assert.Equal(9, details!.AgentVersionId);
        Assert.Equal(traces.Count, details.ToolCalls?.Count);
        Assert.Equal("查询订单", details.ToolCalls![0].Name);
        Assert.Equal(80, details.ToolCalls[0].DurationMs);
        Assert.Equal("汇总结果", details.ToolCalls[1].Name);
    }

    /// <summary>损坏的轨迹 JSON 不得让详情读取整体失败（降级为无轨迹）。</summary>
    [Fact]
    public async Task 轨迹JSON损坏时详情仍可读取()
    {
        var id = await InsertRunDirectly(41, "100:20261216010218", 1,
            SysAiAgentRun.StatusSucceeded, DateTime.UtcNow.AddDays(-1), "{ not json");

        var details = await _store.GetDetailsAsync(id);

        Assert.NotNull(details);
        Assert.Null(details!.ToolCalls);
    }

    [Fact]
    public async Task 清理仅删除超期终态运行()
    {
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var recent = DateTime.UtcNow.AddDays(-1);
        var expiredTerminal = await InsertRunDirectly(51, "100:20260101000001", 1,
            SysAiAgentRun.StatusFailed, old);
        var recentTerminal = await InsertRunDirectly(52, "100:20261215000001", 1,
            SysAiAgentRun.StatusSucceeded, recent);
        var expiredRunning = await InsertRunDirectly(53, "100:20260101000002", 1,
            SysAiAgentRun.StatusRunning, old);

        var removed = await _store.PurgeExpiredTerminalAsync(DateTime.UtcNow.AddDays(-7), batchSize: 10);

        Assert.Equal(1, removed);
        Assert.Null(await _store.FindByIdAsync(expiredTerminal));
        Assert.NotNull(await _store.FindByIdAsync(recentTerminal));
        // 运行中行即使超期也不得被归档删除（避免实例仍在写却被清掉）
        Assert.NotNull(await _store.FindByIdAsync(expiredRunning));
    }

    /// <summary>分批删除：单批受 batchSize 限制，多轮循环可清空全部超期终态。</summary>
    [Fact]
    public async Task 清理按批循环删除()
    {
        var old = DateTime.UtcNow.AddDays(-30);
        await InsertRunDirectly(61, "100:20261116000001", 1, SysAiAgentRun.StatusSucceeded, old);
        await InsertRunDirectly(62, "100:20261116000002", 1, SysAiAgentRun.StatusCancelled, old);
        await InsertRunDirectly(63, "100:20261116000003", 1, SysAiAgentRun.StatusNeedsAttention, old);

        var first = await _store.PurgeExpiredTerminalAsync(DateTime.UtcNow.AddDays(-7), batchSize: 2);
        var second = await _store.PurgeExpiredTerminalAsync(DateTime.UtcNow.AddDays(-7), batchSize: 2);
        var third = await _store.PurgeExpiredTerminalAsync(DateTime.UtcNow.AddDays(-7), batchSize: 2);

        Assert.Equal(2, first);
        Assert.Equal(1, second);
        Assert.Equal(0, third);
    }

    private static AiAgentRunCreate NewCreate(string runKey) => new(
        runKey, 100, "每日巡检", 1, SysAiAgentRun.IdentityCreator, 1, runKey, 7, 10, 5000, DateTime.UtcNow);

    private async Task<long> InsertRunDirectly(long id, string runKey, long ownerUserId, string status,
        DateTime createTime, string? toolCallsJson = null)
    {
        await _fsql.Insert(new SysAiAgentRun
        {
            Id = id,
            RunKey = runKey,
            JobId = 100,
            OwnerUserId = ownerUserId,
            RunIdentity = SysAiAgentRun.IdentityCreator,
            ExecutedUserId = ownerUserId,
            SessionId = runKey,
            AgentId = 7,
            Status = status,
            Attempts = 1,
            MaxTurns = 10,
            UsedTurns = 1,
            BudgetTokens = 0,
            UsedTokens = 10,
            ToolCallsJson = toolCallsJson,
            DeliveryStatus = SysAiAgentRun.DeliveryDelivered,
            FinishedAt = SysAiAgentRun.TerminalStatuses.Contains(status) ? createTime : null,
            CreateTime = createTime,
            UpdateTime = createTime
        }).ExecuteAffrowsAsync();
        return id;
    }
}
