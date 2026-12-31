using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using System.Globalization;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 编译产物写入的 SQLite 契约测试：结构节点跨批次（单批 200）落库完整，
/// 守护开放泛型批量插入在多批切片下不丢行。
/// </summary>
public sealed class AiKnowledgeCompileStoreSqliteTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly MutableTimeProvider _clock;
    private readonly AiKnowledgeCompileStore _store;
    private readonly AiKnowledgeCompileArtifactReader _artifactReader;

    public AiKnowledgeCompileStoreSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_compile_store");
        // 使用整秒可控时钟：SQLite datetime 绑定参数只保留秒，入队与领取须落在同一秒才能通过延迟过滤。
        _clock = new MutableTimeProvider(new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc));
        new AiKnowledgeCompileEntityMappings().Apply(_database.Fsql);
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeCompileState>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeStructureNode>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgePageIndex>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeWiki>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeEntity>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeRelation>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeOntologyAssertion>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeClaim>();
        _store = new AiKnowledgeCompileStore(_database.Fsql, _clock,
            NullLogger<AiKnowledgeCompileStore>.Instance,
            new AiKnowledgeCompileLeaseStore(_database.Fsql,
                NullLogger<AiKnowledgeCompileLeaseStore>.Instance),
            new AiKnowledgeCompileArtifactWriter(_database.Fsql),
            new AiKnowledgeCompileHealthReader(_database.Fsql));
        _artifactReader = new AiKnowledgeCompileArtifactReader(_database.Fsql);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 完成编译_跨批次写入全部结构节点()
    {
        var claim = await BeginAsync(100, 200, generation: 1);

        // 201 个节点 = 两个批次（200 + 1），覆盖开放泛型插入的多批切片路径。
        var nodes = Enumerable.Range(1, 201).Select(index =>
        {
            var node = AiKnowledgeStructureNode.Create(100, 200, null, AiKnowledgeStructureNode.TypeRoot,
                $"节点{index}", 0, index, index.ToString(CultureInfo.InvariantCulture), pageNo: null);
            node.Id = 5_000 + index;
            return node;
        }).ToArray();

        await _store.CompleteArtifactsAsync(100, 200, claim.RunToken, claim.StartedRunSeq, "digest-1", 1,
            new AiKnowledgeCompileArtifactCounts(201, 0, 0), nodes, [], [], null,
            new DateTime(2026, 12, 25, 0, 1, 0, DateTimeKind.Utc));

        var tree = await _artifactReader.LoadTreeAsync(100, 200);
        Assert.Equal(201, tree.Count);
        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Ready, state!.Status);
    }

    [Fact]
    public async Task 完成编译应替换旧Claim且Purge清理Claim与产物()
    {
        var now = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        var firstClaim = await BeginAsync(100, 200, generation: 1, force: false);
        var first = Claim(7001, "第一条陈述");
        await _store.CompleteArtifactsAsync(100, 200, firstClaim.RunToken, firstClaim.StartedRunSeq,
            "digest-c1", 1, new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null,
            now.AddMinutes(1), [first]);

        Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(1, (await _store.LoadStateAsync(100, 200))!.GetArtifactCounts().Claims);

        var secondClaim = await BeginAsync(100, 200, generation: 1, force: true);
        await _store.CompleteArtifactsAsync(100, 200, secondClaim.RunToken, secondClaim.StartedRunSeq,
            "digest-c2", 1, new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null,
            now.AddMinutes(3), [Claim(7002, "第二条陈述")]);

        var remaining = Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(7002, remaining.Id);

        await _store.PurgeAsync(100, 200);
        Assert.Empty(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Null(await _store.LoadStateAsync(100, 200));
    }

    [Fact]
    public async Task 同一任务并发领取有且仅有一个成功者()
    {
        await _store.RequestAsync(new CompileEnqueueIntent(100, 200, 1, Force: false));

        var first = await _store.ClaimNextAsync("owner-a", TimeSpan.FromMinutes(5), 5,
            _clock.GetUtcNow().UtcDateTime);
        var second = await _store.ClaimNextAsync("owner-b", TimeSpan.FromMinutes(5), 5,
            _clock.GetUtcNow().UtcDateTime);

        Assert.NotNull(first);
        // 租约未过期前另一实例不得抢占同一行，避免双写产物。
        Assert.Null(second);
        Assert.Equal("owner-a", (await _store.LoadStateAsync(100, 200))!.LeaseOwner);
    }

    [Fact]
    public async Task 心跳只允许当前令牌持有者续租()
    {
        var claim = await BeginAsync(100, 200, generation: 1);
        var now = _clock.GetUtcNow().UtcDateTime;

        Assert.True(await _store.RenewLeaseAsync(100, 200, claim.RunToken, "sqlite-test-owner",
            now.AddMinutes(10), now));
        Assert.False(await _store.RenewLeaseAsync(100, 200, "stale-token", "sqlite-test-owner",
            now.AddMinutes(10), now));
        Assert.False(await _store.RenewLeaseAsync(100, 200, claim.RunToken, "other-owner",
            now.AddMinutes(10), now));
    }

    [Fact]
    public async Task 释放租约后立即可重领且尝试次数递增()
    {
        var first = await BeginAsync(100, 200, generation: 1);
        var now = _clock.GetUtcNow().UtcDateTime;
        await _store.ReleaseLeaseAsync(100, 200, first.RunToken, now);

        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Pending, state!.Status);
        Assert.Null(state.RunToken);

        var second = await _store.ClaimNextAsync("sqlite-test-owner-2", TimeSpan.FromMinutes(5), 5, now);
        Assert.NotNull(second);
        Assert.NotEqual(first.RunToken, second!.RunToken);
        Assert.Equal(first.AttemptCount + 1, second.AttemptCount);
    }

    [Fact]
    public async Task 过期租约可被重领并在尝试耗尽后收口失败()
    {
        var first = await BeginAsync(100, 200, generation: 1);
        _clock.Now = _clock.Now.AddMinutes(10);
        var now = _clock.GetUtcNow().UtcDateTime;

        var reclaimed = await _store.ClaimNextAsync("owner-b", TimeSpan.FromMinutes(5), maxAttempts: 2, now);
        Assert.NotNull(reclaimed);
        Assert.Equal(first.AttemptCount + 1, reclaimed!.AttemptCount);

        _clock.Now = _clock.Now.AddMinutes(10);
        now = _clock.GetUtcNow().UtcDateTime;
        var terminal = await _store.ClaimNextAsync("owner-c", TimeSpan.FromMinutes(5), maxAttempts: 2, now);

        // 第二次过期时 AttemptCount 已达上限：直接落 failed/retry 不再无限重领。
        Assert.Null(terminal);
        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Failed, state!.Status);
        Assert.Equal(AiKnowledgeCompileErrorCodes.LeaseExpired, state.ErrorCode);
    }

    [Fact]
    public async Task 重复入队合并序号且force不被非force覆盖()
    {
        var first = await _store.RequestAsync(new CompileEnqueueIntent(100, 200, 1, Force: false,
            Priority: AiKnowledgeCompileState.ManualPriority));
        var coalesced = await _store.RequestAsync(new CompileEnqueueIntent(100, 200, 2, Force: true,
            Priority: AiKnowledgeCompileState.AutomaticPriority));
        await _store.RequestAsync(new CompileEnqueueIntent(100, 200, 2, Force: false));

        Assert.Equal(1, first.AcceptedCount);
        Assert.True(coalesced.CoalescedCount >= 1);
        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(3, state!.RequestedSeq);
        Assert.True(state.RequestedForce);
        Assert.Equal(2, state.TargetIndexGeneration);
        Assert.Equal(AiKnowledgeCompileState.ManualPriority, state.Priority);
    }

    [Fact]
    public async Task 执行中再入队保留租约并追加目标序号()
    {
        var claim = await BeginAsync(100, 200, generation: 1);
        var outcome = await _store.RequestAsync(new CompileEnqueueIntent(100, 200, 1, Force: false));

        Assert.Equal(1, outcome.CoalescedCount);
        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Compiling, state!.Status);
        Assert.Equal(claim.RunToken, state.RunToken);
        Assert.Equal(2, state.RequestedSeq);
        Assert.Equal(1, state.StartedRunSeq);
    }

    [Fact]
    public async Task 失效令牌的失败与跳过写入被拒绝()
    {
        var claim = await BeginAsync(100, 200, generation: 1);
        var now = _clock.GetUtcNow().UtcDateTime;

        await _store.FailAsync(100, 200, "stale-token", AiKnowledgeCompileErrorCodes.ModelUnavailable,
            "旧执行者失败", retryable: false, maxAttempts: 5, retryDelay: TimeSpan.Zero, now);
        var unchanged = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Compiling, unchanged!.Status);
        Assert.Null(unchanged.ErrorCode);

        await _store.SkipAsync(100, 200, "stale-token", AiKnowledgeCompileErrorCodes.CompileDisabled, "旧执行者跳过");
        Assert.Equal(AiKnowledgeCompileStatus.Compiling, (await _store.LoadStateAsync(100, 200))!.Status);

        await _store.FailAsync(100, 200, claim.RunToken, AiKnowledgeCompileErrorCodes.ModelUnavailable,
            "真实失败", retryable: false, maxAttempts: 5, retryDelay: TimeSpan.Zero, now);
        var failed = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Failed, failed!.Status);
        Assert.Null(failed.RunToken);
    }

    [Fact]
    public async Task 代次刷新与延迟重试均要求令牌匹配()
    {
        var claim = await BeginAsync(100, 200, generation: 1);
        var now = _clock.GetUtcNow().UtcDateTime;

        await _store.SupersedeTargetAsync(100, 200, "stale-token", 2, now);
        Assert.Equal(AiKnowledgeCompileStatus.Compiling, (await _store.LoadStateAsync(100, 200))!.Status);

        await _store.SupersedeTargetAsync(100, 200, claim.RunToken, 2, now);
        var superseded = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Pending, superseded!.Status);
        Assert.Equal(2, superseded.TargetIndexGeneration);
        Assert.Null(superseded.RunToken);
    }

    private async Task<AiKnowledgeCompileClaim> BeginAsync(long knowledgeId, long documentId, int generation,
        bool force = false)
    {
        await _store.RequestAsync(new CompileEnqueueIntent(knowledgeId, documentId, generation, force));
        var claim = await _store.ClaimNextAsync("sqlite-test-owner", TimeSpan.FromMinutes(5), 5,
            _clock.GetUtcNow().UtcDateTime);
        Assert.NotNull(claim);
        return claim!;
    }

    private static AiKnowledgeClaim Claim(long id, string statement)
    {
        var claim = AiKnowledgeClaim.Create(100, 200, 3001, statement, "原文引文", 0, 4, "exact");
        claim.Id = id;
        return claim;
    }

    private sealed class MutableTimeProvider(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }
}
