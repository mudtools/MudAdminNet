using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeIndexLeaseStoreSqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_index_lease_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeIndexLeaseStore _leaseStore;
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeIndexPublicationStore _publicationStore;
    private readonly AiKnowledgeProofreadSnapshotMigrator _proofreadMigrator;
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    public AiKnowledgeIndexLeaseStoreSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorOutbox>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorDelete>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrSnapshot>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrCorrection>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrPublishTask>();
            fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        // 与生产一致：审计 AOP 在插入前回填雪花主键，否则同一文档的多个分段会撞主键。
        AuditAop.Register(_fsql, TimeProvider.System);
        new AiKnowledgeEntityMappings().Apply(_fsql);
        // 与生产（FreeSqlConfigurator）一致：注册 del_flag 逻辑删除全局过滤器，软删语义依赖它。
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        _leaseStore = new AiKnowledgeIndexLeaseStore(_fsql, new FixedTimeProvider(_now), queryScope, outboxWriter,
            NullLogger<AiKnowledgeIndexLeaseStore>.Instance);
        _documentStore = new AiKnowledgeDocumentStore(_fsql, new FixedTimeProvider(_now), queryScope,
            outboxWriter, Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
        var snapshotStore = Substitute.For<IAiKnowledgeOcrSnapshotStore>();
        var publicationIdGenerator = Substitute.For<IIdGenerator>();
        var publicationIdSequence = 9100L;
        publicationIdGenerator.NextId().Returns(_ => publicationIdSequence++);
        _publicationStore = new AiKnowledgeIndexPublicationStore(_fsql, outboxWriter,
            Options.Create(new AiRagOptions()),
            new AiKnowledgeIndexPublicationWriter(_fsql,
                snapshotStore, Substitute.For<IAiKnowledgeOcrPublishTaskStore>()), publicationIdGenerator);
        _proofreadMigrator = new AiKnowledgeProofreadSnapshotMigrator(
            new AiKnowledgeOcrCorrectionStore(_fsql, Substitute.For<IIdGenerator>()),
            new AiKnowledgeOcrSnapshotStore(_fsql, Substitute.For<IIdGenerator>()),
            NullLogger<AiKnowledgeProofreadSnapshotMigrator>.Instance);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 租约应阻止重复抢占并允许过期文档重抢()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var first = await _leaseStore.ClaimAsync(document.Id, _now, 10, 3, default);
        Assert.NotNull(first);
        // 抢占即分配运行标识并落库；重抢必须换发新标识，旧尝试据此失效。
        var claimed = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(first!.RunId, claimed!.LastRunId);
        Assert.Null(await _leaseStore.ClaimAsync(document.Id, _now.AddMinutes(1), 10, 3, default));

        var reclaimed = await _leaseStore.ClaimAsync(document.Id, _now.AddMinutes(11), 10, 3, default);
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed.Attempts);
        Assert.Equal(_now.AddMinutes(21), reclaimed.LeaseUntil);
        Assert.NotEqual(first.RunId, reclaimed.RunId);
    }

    [Fact]
    public async Task 亚毫秒租约应使用数据库读回精度并支持完成与失败()
    {
        var now = _now.AddTicks(1_234_567);
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, now, 10, 3, default);
        var saved = await _documentStore.GetDocumentAsync(document.Id);

        Assert.NotNull(lease);
        Assert.Equal(saved!.LeaseUntil, lease.LeaseUntil);
        var chunks = new[]
        {
            new AiKnowledgeIndexChunk(1, "第一段", 3, new ReadOnlyMemory<float>(new float[] { 1, 0, 0 }))
        };
        var target = new AiVectorTargetSnapshot(900, row.Id, document.Id, lease.Generation, lease.Attempts,
            AiVectorStoreOptions.BuiltIn, "collection", 3, "embedding");
        Assert.True(await new CompleteAiKnowledgeDocumentCommandHandler(_documentStore, _leaseStore,
            _publicationStore, _proofreadMigrator, new FixedTimeProvider(now))
            .Handle(new CompleteAiKnowledgeDocumentCommand(lease, chunks, target), default));
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, (await _documentStore.GetDocumentAsync(document.Id))!.Status);

        var failedRow = await AddKnowledgeAsync();
        var failedDocument = await AddDocumentAsync(failedRow.Id);
        var failedLease = await _leaseStore.ClaimAsync(failedDocument.Id, now, 10, 3, default);
        Assert.True(await new FailAiKnowledgeDocumentCommandHandler(_leaseStore)
            .Handle(new FailAiKnowledgeDocumentCommand(failedLease!, "测试失败"), default));
        var failed = await _documentStore.GetDocumentAsync(failedDocument.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Failed, failed!.Status);
        Assert.Equal("测试失败", failed.LastError);
        Assert.Null(failed.LeaseUntil);
    }

    [Fact]
    public async Task 完成命令应原样保留缺向量块的状态原因码与内容类别()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 10, 3, default);
        var chunks = new[]
        {
            new AiKnowledgeIndexChunk(1, "有向量段", 2, new ReadOnlyMemory<float>(new float[] { 1, 0, 0 }),
                VectorStatus: AiKnowledgeChunkVectorStatus.TruncatedEmbedded,
                VectorDimension: 3, ContentKind: "table"),
            new AiKnowledgeIndexChunk(2, "缺向量段", 2, ReadOnlyMemory<float>.Empty,
                VectorStatus: AiKnowledgeChunkVectorStatus.SkippedBlocksBudget,
                VectorReasonCode: AiKnowledgeVectorReasonCodes.BlocksBudget,
                VectorDimension: 0, ContentKind: "placeholder")
        };
        var target = new AiVectorTargetSnapshot(9500, row.Id, document.Id, lease!.Generation, lease.Attempts,
            AiVectorStoreOptions.BuiltIn, "collection", 3, "embedding");

        Assert.True(await new CompleteAiKnowledgeDocumentCommandHandler(_documentStore, _leaseStore,
            _publicationStore, _proofreadMigrator, new FixedTimeProvider(_now))
            .Handle(new CompleteAiKnowledgeDocumentCommand(lease, chunks, target), default));

        var persisted = await _fsql.Select<AiKnowledgeChunk>().Where(c => c.DocumentId == document.Id)
            .OrderBy(c => c.ChunkNo).ToListAsync();
        Assert.Equal(2, persisted.Count);
        Assert.Equal(AiKnowledgeChunkVectorStatus.TruncatedEmbedded, persisted[0].VectorStatus);
        Assert.Equal(3, persisted[0].VectorDimension);
        Assert.Equal("table", persisted[0].ContentKind);
        Assert.Equal(AiKnowledgeChunkVectorStatus.SkippedBlocksBudget, persisted[1].VectorStatus);
        Assert.Equal(AiKnowledgeVectorReasonCodes.BlocksBudget, persisted[1].VectorReasonCode);
        Assert.Equal("placeholder", persisted[1].ContentKind);
    }

    [Fact]
    public async Task 过期租约达到最大次数应终结为失败()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                Status = AiKnowledgeDocumentStatus.Processing,
                Attempts = 3,
                LeaseUntil = _now.AddMinutes(-1)
            }).Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        Assert.Null(await _leaseStore.ClaimAsync(document.Id, _now, 10, 3));
        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Failed, saved!.Status);
        Assert.Equal(3, saved.Attempts);
        Assert.Null(saved.LeaseUntil);
        Assert.Contains("最大重试次数", saved.LastError);
    }

    [Fact]
    public async Task 索引进度上报只改阶段与百分比且过期租约无效()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 5, 3);
        Assert.NotNull(lease);
        var claimed = await _documentStore.GetDocumentAsync(document.Id);
        var version = claimed!.Version;

        await _leaseStore.ReportIndexProgressAsync(document.Id, lease!.Generation, lease.LeaseUntil,
            lease.RunId, AiKnowledgeIndexProgress.StageEmbedding, 42);

        var reported = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeIndexProgress.StageEmbedding, reported!.IndexStage);
        Assert.Equal(42, reported.IndexProgress);
        // 进度只是心跳：不能推进资源版本，否则会与完成命令的版本 CAS 互相踩踏。
        Assert.Equal(version, reported.Version);

        // 租约已变化的旧任务写入必须无效（fencing）。
        await _leaseStore.ReportIndexProgressAsync(document.Id, lease.Generation,
            lease.LeaseUntil.AddMinutes(1), lease.RunId, AiKnowledgeIndexProgress.StageEmbedding, 90);
        Assert.Equal(42, (await _documentStore.GetDocumentAsync(document.Id))!.IndexProgress);
    }

    [Fact]
    public async Task 旧运行标识不得改写进度也不得读取取消标志()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 5, 3);
        Assert.NotNull(lease);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.CancelRequested, true)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        Assert.True(await _leaseStore.IsCancelRequestedAsync(document.Id, lease!.Generation, lease.RunId));
        Assert.False(await _leaseStore.IsCancelRequestedAsync(document.Id, lease.Generation, "stale-run"));

        // 被取代尝试的迟到心跳：租约与代次都吻合，仅运行标识已易主，必须无效。
        await _leaseStore.ReportIndexProgressAsync(document.Id, lease.Generation, lease.LeaseUntil,
            "stale-run", AiKnowledgeIndexProgress.StageEmbedding, 80);
        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeIndexProgress.StageIdle, saved!.IndexStage);
        Assert.Equal(0, saved.IndexProgress);
    }

    [Fact]
    public async Task 处理中取消只打标志且索引器收口后释放租约并退出扫描()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var leaseStore = CreateLeaseStore(currentUser, guard);
        var documentStore = CreateDocumentStore(currentUser, guard);
        var lease = await leaseStore.ClaimAsync(document.Id, _now, 5, 3);
        Assert.NotNull(lease);

        Assert.True(await leaseStore.RequestCancelAsync(knowledge.Id, document.Id, _now));
        var flagOnly = await documentStore.GetDocumentAsync(document.Id);
        // 处理中不能立即改写终态：进行中的完成命令会把状态覆盖回来，只能先打标。
        Assert.Equal(AiKnowledgeDocumentStatus.Processing, flagOnly!.Status);
        Assert.True(flagOnly.CancelRequested);
        // 重复请求幂等。
        Assert.True(await leaseStore.RequestCancelAsync(knowledge.Id, document.Id, _now));

        Assert.True(await leaseStore.IsCancelRequestedAsync(document.Id, lease!.Generation, lease.RunId));
        Assert.True(await leaseStore.CancelIndexAsync(lease, _now));
        // 收口后仍保留本次运行标识，供旧尝试 fencing；重新索引时才清空。
        Assert.NotNull((await documentStore.GetDocumentAsync(document.Id))!.LastRunId);

        var cancelled = await documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, cancelled!.Status);
        Assert.Null(cancelled.LeaseUntil);
        Assert.False(cancelled.CancelRequested);
        Assert.Equal(AiKnowledgeIndexProgress.StageIdle, cancelled.IndexStage);
        // 已取消是终态：不进入自动扫描，需显式重新索引才会回到 Pending。
        Assert.DoesNotContain(document.Id, await documentStore.GetPendingDocumentIdsAsync(100, _now));

        // 过期租约不能再收口（已释放后 CAS 失效）。
        Assert.False(await leaseStore.CancelIndexAsync(lease, _now));

        // 重新索引清空运行标识与取消标志，旧尝试的迟到写入彻底失效。
        Assert.True(await documentStore.ReprocessAsync(knowledge.Id, document.Id, AiKnowledgeOcrMode.Default, _now));
        var requeued = await documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, requeued!.Status);
        Assert.Null(requeued.LastRunId);
    }

    [Fact]
    public async Task 待处理取消直接转终态且重新索引回到待处理()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var leaseStore = CreateLeaseStore(currentUser, guard);
        var documentStore = CreateDocumentStore(currentUser, guard);

        Assert.True(await leaseStore.RequestCancelAsync(knowledge.Id, document.Id, _now));
        var cancelled = await documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, cancelled!.Status);

        Assert.True(await documentStore.ReprocessAsync(knowledge.Id, document.Id, AiKnowledgeOcrMode.Default, _now));
        var requeued = await documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, requeued!.Status);
        Assert.False(requeued.CancelRequested);
    }

    private AiKnowledgeIndexLeaseStore CreateLeaseStore(ICurrentUser currentUser, IAiKnowledgeAccessGuard guard)
        => new(_fsql, new FixedTimeProvider(_now),
            new AiKnowledgeQueryScope(currentUser, guard), new AiKnowledgeVectorOutboxWriter(_fsql),
            NullLogger<AiKnowledgeIndexLeaseStore>.Instance);

    private AiKnowledgeDocumentStore CreateDocumentStore(ICurrentUser currentUser, IAiKnowledgeAccessGuard guard)
        => new(_fsql, new FixedTimeProvider(_now), new AiKnowledgeQueryScope(currentUser, guard),
            new AiKnowledgeVectorOutboxWriter(_fsql), Substitute.For<IDocumentKnowledgeImportGuard>(),
            Options.Create(new AiRagOptions()));

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(long ownerId = 1)
    {
        var row = AiKnowledgeBase.Create("测试知识库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
        row.Id = 100 + Random.Shared.Next(10000);
        row.CreateDept = 100;
        await _fsql.Insert(row).ExecuteAffrowsAsync();
        return row;
    }

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long knowledgeId)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, knowledgeId + 1000, "测试.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = knowledgeId + 2000;
        await _documentStore.AddDocumentAsync(document);
        return document;
    }

    private sealed class SelfUser(long userId) : ICurrentUser
    {
        public LoginUser LoginUser { get; } = new()
        {
            UserId = userId,
            DeptId = 100,
            Roles = [new RoleDto(1, "测试角色", "tester", "5", "0")]
        };
    }

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
