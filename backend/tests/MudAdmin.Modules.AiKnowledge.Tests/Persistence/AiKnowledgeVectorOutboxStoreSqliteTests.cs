using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeVectorOutboxStoreSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long SourceOssId = 300;
    private const string Provider = "Fake";
    private const string ProofreadSourceSha256 =
        "1111111111111111111111111111111111111111111111111111111111111111";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_vector_sync_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly MutableTimeProvider _time = new(new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc));
    private readonly AiKnowledgeVectorOutboxStore _outboxStore;
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeIndexLeaseStore _leaseStore;
    private readonly AiKnowledgeIndexPublicationStore _publicationStore;
    private readonly AiKnowledgeRetrievalReadStore _readStore;
    private readonly AiKnowledgeOcrPublishTaskStore _publishTaskStore;
    private readonly AiKnowledgeOcrSnapshotStore _snapshotStore;
    private readonly SequentialIdGenerator _idGenerator = new(1000);
    private readonly FakeVectorStore _store = new();

    public AiKnowledgeVectorOutboxStoreSqliteTests()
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
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        // 与生产（FreeSqlConfigurator）一致：注册 del_flag 逻辑删除全局过滤器，软删语义依赖它。
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        _publishTaskStore = new AiKnowledgeOcrPublishTaskStore(_fsql, _idGenerator);
        _snapshotStore = new AiKnowledgeOcrSnapshotStore(_fsql, _idGenerator);
        var publicationWriter = new AiKnowledgeIndexPublicationWriter(_fsql, _snapshotStore, _publishTaskStore);
        _outboxStore = new AiKnowledgeVectorOutboxStore(_fsql, outboxWriter,
            new AiKnowledgeProofreadOutboxSynchronizer(_fsql, outboxWriter, _publishTaskStore));
        _documentStore = new AiKnowledgeDocumentStore(_fsql, _time, queryScope, outboxWriter,
            Substitute.For<IDocumentKnowledgeImportGuard>(),
            Options.Create(new AiRagOptions()));
        _leaseStore = new AiKnowledgeIndexLeaseStore(_fsql, _time, queryScope, outboxWriter,
            NullLogger<AiKnowledgeIndexLeaseStore>.Instance);
        _publicationStore = new AiKnowledgeIndexPublicationStore(_fsql, outboxWriter,
            Options.Create(new AiRagOptions()), publicationWriter, _idGenerator);
        _readStore = new AiKnowledgeRetrievalReadStore(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 外部索引应保持旧代次可读直到新代次发布()
    {
        var lease = await SeedProcessingAsync();
        var firstTarget = await PrepareAsync(lease, 500);
        var firstWork = await _outboxStore.ClaimVectorOutboxAsync("owner-1", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(firstWork);
        Assert.True(firstWork.RequiresUpsert);
        Assert.Equal([$"{firstTarget.TargetId}:{firstTarget.TargetId}"],
            firstWork.Records.Select(record => record.Id));
        await _outboxStore.MarkVectorUpsertedAsync(firstWork.OutboxId, firstWork.Version, firstWork.OwnerId,
            firstWork.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(firstWork.OutboxId, firstWork.Version, firstWork.OwnerId,
            firstWork.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));

        Assert.True(await _documentStore.ReprocessAsync(KnowledgeId, DocumentId, AiKnowledgeOcrMode.Default,
            _time.Now));
        var secondLease = await _leaseStore.ClaimAsync(DocumentId, _time.Now, 5, 3);
        Assert.NotNull(secondLease);
        await _publicationStore.PrepareExternalAsync(secondLease, Chunks(secondLease, 501), Target(secondLease, 501),
            _time.Now);

        var pending = await _documentStore.GetDocumentAsync(DocumentId);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, pending!.Status);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Syncing, pending.VectorSyncStatus);
        Assert.Equal(firstTarget.TargetId, pending.PublishedTargetId);
        var published = await _readStore.ListRetrievalTargetsAsync([KnowledgeId]);
        var publishedTarget = Assert.Single(published);
        Assert.Equal(firstTarget.TargetId, publishedTarget.Target.TargetId);
        Assert.Equal(firstTarget.Generation, publishedTarget.Generation);
        Assert.Equal(firstTarget.Generation, publishedTarget.Target.Generation);
        Assert.Equal(secondLease.Generation, pending.IndexGeneration);
        Assert.NotEqual(publishedTarget.Generation, pending.IndexGeneration);
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.VectorTargetId == firstTarget.TargetId)
            .ToListAsync());
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.VectorTargetId == 501).ToListAsync());
    }

    [Fact]
    public async Task 已确认写入的任务重试只发布本地且不再次调用提供程序()
    {
        var lease = await SeedProcessingAsync();
        var target = await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        await _outboxStore.MarkVectorUpsertedAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil);

        var retry = await _outboxStore.ClaimVectorOutboxAsync("retry", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(retry);
        Assert.False(retry.RequiresUpsert);
        await _outboxStore.PublishVectorOutboxAsync(retry.OutboxId, retry.Version, retry.OwnerId,
            retry.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));

        Assert.Equal(target.TargetId, (await _documentStore.GetDocumentAsync(DocumentId))!.PublishedTargetId);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Synced,
            (await _documentStore.GetDocumentAsync(DocumentId))!.VectorSyncStatus);
        Assert.Equal(target.TargetId,
            Assert.Single(await _readStore.ListRetrievalTargetsAsync([KnowledgeId, 999])).Target.TargetId);
    }

    [Fact]
    public async Task 过期所有者应被fencing拒绝且不能抢跑发布()
    {
        var lease = await SeedProcessingAsync();
        await PrepareAsync(lease, 500);
        var first = await _outboxStore.ClaimVectorOutboxAsync("first", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(first);
        _time.Now = _time.Now.AddMinutes(3);
        var second = await _outboxStore.ClaimVectorOutboxAsync("second", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(second);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            _outboxStore.PublishVectorOutboxAsync(first.OutboxId, first.Version, first.OwnerId, first.LeaseUntil,
                _time.Now, TimeSpan.FromMinutes(10)));
        await _outboxStore.MarkVectorUpsertedAsync(second.OutboxId, second.Version, second.OwnerId, second.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(second.OutboxId, second.Version, second.OwnerId,
            second.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));
        Assert.NotNull((await _documentStore.GetDocumentAsync(DocumentId))!.PublishedTargetId);
    }

    [Fact]
    public async Task 删除应同事务留下自包含墓碑并在保留期后复扫完成()
    {
        var lease = await SeedProcessingAsync();
        var target = await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        await _outboxStore.MarkVectorUpsertedAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(work.OutboxId, work.Version, work.OwnerId,
            work.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));

        Assert.True(await _documentStore.DeleteDocumentAsync(KnowledgeId, DocumentId));
        Assert.Null(await _documentStore.GetDocumentAsync(DocumentId));
        Assert.Empty(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.DocumentId == DocumentId).ToListAsync());
        var tombstone = await _fsql.Select<AiKnowledgeVectorDelete>().FirstAsync();
        Assert.Equal([$"{target.TargetId}:{target.TargetId}"],
            JsonSerializer.Deserialize<string[]>(tombstone.VectorIdsJson) ?? []);
        Assert.Equal(AiKnowledgeVectorOutboxStatus.Succeeded,
            (await _fsql.Select<AiKnowledgeVectorOutbox>().FirstAsync())!.Status);

        var cleanup = await _outboxStore.ClaimVectorDeleteAsync("cleaner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(cleanup);
        Assert.Equal(target.Collection, cleanup.Target.Collection);
        await _store.DeleteAsync(cleanup.Target.Collection, cleanup.VectorIds);
        await _store.DeleteByFilterAsync(cleanup.Target.Collection, new AiVectorFilter([KnowledgeId],
            [DocumentId], new Dictionary<long, int> { [DocumentId] = target.Generation }));
        await _outboxStore.MarkVectorDeleteCleanedAsync(cleanup.DeleteId, cleanup.Version, cleanup.OwnerId,
            cleanup.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));
        Assert.Null(await _outboxStore.ClaimVectorDeleteAsync("early", _time.Now.AddMinutes(9),
            TimeSpan.FromMinutes(2)));

        _time.Now = _time.Now.AddMinutes(10);
        var final = await _outboxStore.ClaimVectorDeleteAsync("final", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(final);
        await _outboxStore.MarkVectorDeleteCleanedAsync(final.DeleteId, final.Version, final.OwnerId,
            final.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));
        Assert.Equal(AiKnowledgeVectorDeleteStatus.Succeeded,
            (await _fsql.Select<AiKnowledgeVectorDelete>().FirstAsync())!.Status);
    }

    [Fact]
    public async Task 删除事务回滚应恢复文档分段与墓碑()
    {
        var lease = await SeedProcessingAsync();
        await PrepareAsync(lease, 500);
        using var uow = _fsql.CreateUnitOfWork();
        var transactionalDocumentStore = new AiKnowledgeDocumentStore(uow.Orm, _time,
            new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
                Substitute.For<IAiKnowledgeAccessGuard>()),
            new AiKnowledgeVectorOutboxWriter(uow.Orm),
            Substitute.For<IDocumentKnowledgeImportGuard>(),
            Options.Create(new AiRagOptions()));
        Assert.True(await transactionalDocumentStore.DeleteDocumentAsync(KnowledgeId, DocumentId));
        uow.Rollback();

        Assert.NotNull(await _documentStore.GetDocumentAsync(DocumentId));
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.DocumentId == DocumentId).ToListAsync());
        Assert.Empty(await _fsql.Select<AiKnowledgeVectorDelete>().ToListAsync());
    }

    [Fact]
    public async Task 失败的外部同步应在到期后重新抢占且仍要求写入()
    {
        var lease = await SeedProcessingAsync();
        await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        var retryAt = _time.Now.AddSeconds(30);
        await _outboxStore.FailVectorOutboxAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil,
            "提供程序不可用", retryAt);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Failed,
            (await _documentStore.GetDocumentAsync(DocumentId))!.VectorSyncStatus);
        Assert.Null(await _outboxStore.ClaimVectorOutboxAsync("early", retryAt.AddMilliseconds(-1),
            TimeSpan.FromMinutes(2)));

        _time.Now = retryAt;
        var retry = await _outboxStore.ClaimVectorOutboxAsync("retry", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(retry);
        Assert.True(retry.RequiresUpsert);
        Assert.Equal(work.Target.TargetId, retry.Target.TargetId);
    }

    [Fact]
    public async Task 重处理应幂等补偿未发布目标并等待活跃写入租约结束()
    {
        var lease = await SeedProcessingAsync();
        await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);

        Assert.True(await _documentStore.ReprocessAsync(KnowledgeId, DocumentId, AiKnowledgeOcrMode.Default,
            _time.Now));
        Assert.True(await _documentStore.ReprocessAsync(KnowledgeId, DocumentId, AiKnowledgeOcrMode.Default,
            _time.Now));
        var tombstone = Assert.Single(await _fsql.Select<AiKnowledgeVectorDelete>().ToListAsync());
        Assert.Equal(work.LeaseUntil, tombstone.NextAttemptAt);
        Assert.Equal(AiKnowledgeVectorOutboxStatus.Superseded,
            (await _fsql.Select<AiKnowledgeVectorOutbox>().FirstAsync())!.Status);
        Assert.Null(await _outboxStore.ClaimVectorDeleteAsync("early", work.LeaseUntil.AddMilliseconds(-1),
            TimeSpan.FromMinutes(2)));

        _time.Now = work.LeaseUntil;
        Assert.NotNull(await _outboxStore.ClaimVectorDeleteAsync("cleaner", _time.Now, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public async Task 墓碑连续失败达上限应转入死信且不再被抢占()
    {
        var lease = await SeedProcessingAsync();
        var target = await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        await _outboxStore.MarkVectorUpsertedAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(work.OutboxId, work.Version, work.OwnerId,
            work.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));
        Assert.True(await _documentStore.DeleteDocumentAsync(KnowledgeId, DocumentId));

        for (var attempt = 1; attempt <= AiKnowledgeVectorDelete.MaxDeleteFailures; attempt++)
        {
            var cleanup = await _outboxStore.ClaimVectorDeleteAsync($"cleaner-{attempt}", _time.Now,
                TimeSpan.FromMinutes(2));
            Assert.NotNull(cleanup);
            var deadLettered = await _outboxStore.FailVectorDeleteAsync(cleanup.DeleteId, cleanup.Version,
                cleanup.OwnerId, cleanup.LeaseUntil, "远端不可用", _time.Now, _time.Now, 10);
            Assert.Equal(attempt >= AiKnowledgeVectorDelete.MaxDeleteFailures, deadLettered);
        }

        var tombstone = await _fsql.Select<AiKnowledgeVectorDelete>().FirstAsync();
        Assert.Equal(AiKnowledgeVectorDeleteStatus.DeadLetter, tombstone.Status);
        Assert.Equal(AiKnowledgeVectorDelete.MaxDeleteFailures, tombstone.FailureCount);
        Assert.NotNull(tombstone.DeadLetteredAt);
        Assert.Null(await _outboxStore.ClaimVectorDeleteAsync("after-dead-letter", _time.Now.AddHours(1),
            TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public async Task 死信重置后应回到待清理并可重新抢占()
    {
        var lease = await SeedProcessingAsync();
        await PrepareAsync(lease, 500);
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        await _outboxStore.MarkVectorUpsertedAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(work.OutboxId, work.Version, work.OwnerId,
            work.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));
        Assert.True(await _documentStore.DeleteDocumentAsync(KnowledgeId, DocumentId));

        var cleanup = await _outboxStore.ClaimVectorDeleteAsync("cleaner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(cleanup);
        Assert.True(await _outboxStore.FailVectorDeleteAsync(cleanup.DeleteId, cleanup.Version, cleanup.OwnerId,
            cleanup.LeaseUntil, "远端不可用", _time.Now, _time.Now, 1));
        Assert.Null(await _outboxStore.ClaimVectorDeleteAsync("blocked", _time.Now, TimeSpan.FromMinutes(2)));

        await _outboxStore.ResetVectorDeleteDeadLetterAsync(KnowledgeId, cleanup.DeleteId);
        var retried = await _outboxStore.ClaimVectorDeleteAsync("retry", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(retried);
        var tombstone = await _fsql.Select<AiKnowledgeVectorDelete>().FirstAsync();
        Assert.Equal(0, tombstone.FailureCount);
        Assert.Null(tombstone.DeadLetteredAt);
    }

    [Fact]
    public async Task 校对发件箱应按文档抢占并切换目标而不动主同步态()
    {
        var (taskId, targetId) = await SeedProofreadTargetAsync();

        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);
        Assert.Equal(targetId, work!.Target.TargetId);
        Assert.True(work.RequiresUpsert);
        await _outboxStore.MarkVectorUpsertedAsync(work.OutboxId, work.Version, work.OwnerId, work.LeaseUntil);
        await _outboxStore.PublishVectorOutboxAsync(work.OutboxId, work.Version, work.OwnerId,
            work.LeaseUntil, _time.Now, TimeSpan.FromMinutes(10));

        var document = (await _documentStore.GetDocumentAsync(DocumentId))!;
        Assert.Equal(targetId, document.PublishedTargetId);
        Assert.Equal(2, document.IndexGeneration);
        Assert.Equal(1, document.ChunkCount);
        Assert.Equal("digest-proofread", document.IndexDigest);
        Assert.Equal("hash-proofread", document.ProofreadAppliedHash);
        Assert.Equal(AiKnowledgeProofreadStatus.Active, document.ProofreadStatus);
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Idle, document.ProofreadSyncStatus);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Synced, document.VectorSyncStatus);
        Assert.Null(document.VectorSyncError);

        var task = await _publishTaskStore.GetTaskAsync(taskId);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Succeeded, task!.Status);
        var outbox = await _fsql.Select<AiKnowledgeVectorOutbox>().FirstAsync();
        Assert.Equal(AiKnowledgeVectorOutboxStatus.Succeeded, outbox!.Status);
        var tombstone = await _fsql.Select<AiKnowledgeVectorDelete>().FirstAsync();
        Assert.Equal([$"500:500"], JsonSerializer.Deserialize<string[]>(tombstone.VectorIdsJson) ?? []);
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.DocumentId == DocumentId).ToListAsync());
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.VectorTargetId == targetId).ToListAsync());
    }

    [Fact]
    public async Task 校对任务被取代时应终态关闭旧发件箱且不切换文档()
    {
        var (_, targetId) = await SeedProofreadTargetAsync();
        var task = await _publishTaskStore.GetLatestActiveTaskAsync(DocumentId);
        task!.Supersede();
        await _publishTaskStore.SaveTaskAsync(task, task.Version);

        Assert.Null(await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2)));

        var outbox = await _fsql.Select<AiKnowledgeVectorOutbox>().FirstAsync();
        Assert.Equal(AiKnowledgeVectorOutboxStatus.Failed, outbox!.Status);
        Assert.Equal("校对发布已被更新的重跑或校对任务取代", outbox.LastError);
        var document = (await _documentStore.GetDocumentAsync(DocumentId))!;
        Assert.Equal(500, document.PublishedTargetId);
        Assert.Equal(1, document.IndexGeneration);
        // 旧代次分段与目标行均不得被移除，留给后续新任务重新发布。
        Assert.True(await _fsql.Select<AiKnowledgeVectorTarget>().Where(a => a.Id == targetId).AnyAsync());
        Assert.True(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.VectorTargetId == targetId).AnyAsync());
    }

    [Fact]
    public async Task 校对同步失败应只写校对错误且不动主代次目标()
    {
        var (taskId, _) = await SeedProofreadTargetAsync();
        var work = await _outboxStore.ClaimVectorOutboxAsync("owner", _time.Now, TimeSpan.FromMinutes(2));
        Assert.NotNull(work);

        await _outboxStore.FailVectorOutboxAsync(work!.OutboxId, work.Version, work.OwnerId, work.LeaseUntil,
            "向量服务不可用", _time.Now.AddSeconds(30));

        var document = (await _documentStore.GetDocumentAsync(DocumentId))!;
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Failed, document.ProofreadSyncStatus);
        Assert.Equal("向量服务不可用", document.ProofreadSyncError);
        Assert.Equal(500, document.PublishedTargetId);
        Assert.Equal(1, document.IndexGeneration);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Synced, document.VectorSyncStatus);
        Assert.Null(document.VectorSyncError);
        var task = await _publishTaskStore.GetTaskAsync(taskId);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Failed, task!.Status);
    }

    [Fact]
    public async Task 外部向量校对预写应保留主代次并登记校对发件箱()
    {
        var (taskId, _) = await SeedProofreadTargetAsync();
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.ProofreadSyncStatus, AiKnowledgeProofreadSyncStatus.Pending)
            .Where(a => a.Id == DocumentId)
            .ExecuteAffrowsAsync();
        var task = await _publishTaskStore.GetTaskAsync(taskId);
        task!.Status = AiKnowledgeOcrPublishTaskStatus.Processing;
        await _publishTaskStore.SaveTaskAsync(task, task.Version);
        await _snapshotStore.SaveSnapshotAsync(AiKnowledgeOcrSnapshot.Create(DocumentId, KnowledgeId,
            SourceOssId, ProofreadSourceSha256, "default", AiKnowledgeOcrMode.Default, 1, "[]", "[]",
            "baseline-hash", 1, 1), null);

        // 种子已占用第 2 代目标，这里用第 3 代验证同文档预写路径。
        const int prepareGeneration = 3;
        const long prepareTargetId = 901;
        var context = new AiKnowledgeProofreadPublishContext(DocumentId, KnowledgeId, taskId, "run-proofread",
            500, prepareGeneration, ProofreadSourceSha256);
        var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "人工片段", 2,
            MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray(), prepareGeneration, prepareTargetId);
        chunk.Id = 1901;
        var target = new AiVectorTargetSnapshot(prepareTargetId, KnowledgeId, DocumentId, prepareGeneration, 1,
            Provider, "collection", 2, "embedding");

        var prepared = await _publicationStore.PrepareExternalProofreadAsync(context, [chunk], target,
            _time.Now, "digest-proofread");

        Assert.Equal(prepareTargetId, prepared);
        var document = (await _documentStore.GetDocumentAsync(DocumentId))!;
        Assert.Equal(500, document.PublishedTargetId);
        Assert.Equal(1, document.IndexGeneration);
        Assert.Equal(1, document.ChunkCount);
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Syncing, document.ProofreadSyncStatus);
        Assert.Equal(AiKnowledgeVectorSyncStatus.Synced, document.VectorSyncStatus);
        Assert.True(await _fsql.Select<AiKnowledgeVectorOutbox>()
            .Where(a => a.PublishMode == AiKnowledgeVectorPublishMode.Proofread && a.ProofreadTaskId == taskId
                && a.TargetId == prepareTargetId)
            .AnyAsync());
        var preparedTask = await _publishTaskStore.GetTaskAsync(taskId);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.VectorSyncing, preparedTask!.Status);

        // 已处于同步中的同代次重放应在进入更新前被领域态拒绝，避免重复插目标/分段。
        await Assert.ThrowsAsync<DomainException>(() =>
            _publicationStore.PrepareExternalProofreadAsync(context, [chunk], target, _time.Now,
                "digest-proofread"));
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().Where(a => a.VectorTargetId == prepareTargetId)
            .ToListAsync());
    }

    private async Task<(long TaskId, long TargetId)> SeedProofreadTargetAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, SourceOssId, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        await _documentStore.AddDocumentAsync(document);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                Status = AiKnowledgeDocumentStatus.Ready,
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced,
                PublishedTargetId = 500,
                IndexGeneration = 1,
                Attempts = 1,
                ChunkCount = 1,
                ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Syncing
            })
            .Where(a => a.Id == DocumentId)
            .ExecuteAffrowsAsync();
        await InsertTargetAsync(500, 1);
        await InsertTargetAsync(900, 2);
        await InsertChunkAsync(500, 1, "旧片段");
        await InsertChunkAsync(900, 2, "人工片段");

        var task = AiKnowledgeOcrPublishTask.Create(DocumentId, KnowledgeId, 400, 1,
            AiKnowledgeOcrPublishMode.Correction, "hash-proofread", 2,
            ProofreadSourceSha256, 500);
        task.Status = AiKnowledgeOcrPublishTaskStatus.VectorSyncing;
        task.PublishDigest = "digest-proofread";
        task.LastRunId = "run-proofread";
        await _publishTaskStore.SaveTaskAsync(task, null);
        await _fsql.Insert(new AiKnowledgeVectorOutbox
        {
            Id = 900,
            TargetId = 900,
            KnowledgeId = KnowledgeId,
            DocumentId = DocumentId,
            IndexGeneration = 2,
            Attempts = 1,
            PublishMode = AiKnowledgeVectorPublishMode.Proofread,
            ProofreadTaskId = task.Id
        }).ExecuteAffrowsAsync();
        return (task.Id, 900);
    }

    private async Task InsertTargetAsync(long targetId, int generation)
    {
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = targetId,
            KnowledgeId = KnowledgeId,
            DocumentId = DocumentId,
            IndexGeneration = generation,
            Attempts = 1,
            Provider = Provider,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding"
        }).ExecuteAffrowsAsync();
    }

    private async Task InsertChunkAsync(long targetId, int generation, string content)
    {
        var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, content, 2,
            MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray(), generation, targetId);
        chunk.Id = targetId;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    private async Task<AiKnowledgeIndexLease> SeedProcessingAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        await _documentStore.AddDocumentAsync(document);
        return await _leaseStore.ClaimAsync(DocumentId, _time.Now, 5, 3) ?? throw new InvalidOperationException("抢占失败");
    }

    private async Task<AiVectorTargetSnapshot> PrepareAsync(AiKnowledgeIndexLease lease, long targetId)
    {
        var target = Target(lease, targetId);
        await _publicationStore.PrepareExternalAsync(lease, Chunks(lease, targetId), target, _time.Now);
        return target;
    }

    private static AiVectorTargetSnapshot Target(AiKnowledgeIndexLease lease, long targetId)
        => new(targetId, KnowledgeId, DocumentId, lease.Generation, lease.Attempts, Provider,
            "collection", 2, "embedding");

    private static AiKnowledgeChunk[] Chunks(AiKnowledgeIndexLease lease, long targetId)
    {
        var chunk = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "片段", 2,
            MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray(), lease.Generation, targetId);
        chunk.Id = targetId;
        return [chunk];
    }

    private sealed class MutableTimeProvider(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }

    private sealed class SequentialIdGenerator(long start) : IIdGenerator
    {
        private long _next = start;
        public long NextId() => Interlocked.Increment(ref _next);
    }

    private sealed class FakeVectorStore : IVectorStore
    {
        public string Provider => "Fake";
        public List<string> Deleted { get; } = [];
        public Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
        {
            Deleted.AddRange(ids);
            return Task.CompletedTask;
        }
        public Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
            int topK, AiVectorFilter filter, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AiVectorMatch>>([]);
        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
