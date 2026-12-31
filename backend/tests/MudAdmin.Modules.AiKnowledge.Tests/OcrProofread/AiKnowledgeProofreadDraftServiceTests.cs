using FreeSql;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 校对草稿服务与存储的并发语义：版本递增、过期版本拒绝、发布入队、快照按代次留档。
/// </summary>
public sealed class AiKnowledgeProofreadDraftServiceTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_ai_proofread_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly SequentialIdGenerator _idGenerator = new();
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeOcrSnapshotStore _snapshotStore;
    private readonly AiKnowledgeOcrCorrectionStore _correctionStore;
    private readonly AiKnowledgeOcrPublishTaskStore _publishTaskStore;

    public AiKnowledgeProofreadDraftServiceTests()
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
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        _documentStore = new AiKnowledgeDocumentStore(_fsql, new FixedTimeProvider(_now), queryScope,
            outboxWriter, Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
        _snapshotStore = new AiKnowledgeOcrSnapshotStore(_fsql, _idGenerator);
        _correctionStore = new AiKnowledgeOcrCorrectionStore(_fsql, _idGenerator);
        _publishTaskStore = new AiKnowledgeOcrPublishTaskStore(_fsql, _idGenerator);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 保存页草稿应递增版本并拒绝过期版本()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        await AddSnapshotAsync(knowledge.Id, document);

        var service = CreateService();
        var context = await service.LoadAsync(knowledge.Id, document.Id);
        var items = new[]
        {
            new ProofreadItemBo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginLineIds = ["g0l0"],
                Text = "改后文本",
                Left = 1,
                Top = 2,
                Right = 90,
                Bottom = 20
            }
        };

        var saved = await service.SavePageAsync(context, 1, 1, items);
        Assert.Equal(1, saved.Version);
        Assert.Equal(AiKnowledgeProofreadStatus.Draft, saved.ProofreadStatus);

        // 同一基线版本上的第二次提交递增版本；持过期版本再提交被乐观锁拒绝。
        var refreshed = await service.LoadAsync(knowledge.Id, document.Id);
        var second = await service.SavePageAsync(refreshed, 1, 1, items);
        Assert.Equal(2, second.Version);
        var latest = await service.LoadAsync(knowledge.Id, document.Id);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => service.SavePageAsync(latest, 1, 1, items));
        var correction = await _correctionStore.GetCorrectionAsync(document.Id);
        Assert.Equal(2, correction!.Version);
        Assert.Equal("g0l0", Assert.Single(ProofreadJsonDecode(correction.DraftJson)[0].Items[0].OriginLineIds));
    }

    [Fact]
    public async Task 发布校对应固化载荷并保留旧任务不被误覆盖()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        await AddSnapshotAsync(knowledge.Id, document);
        var oldTask = AiKnowledgeOcrPublishTask.Create(document.Id, knowledge.Id, 900, 1,
            AiKnowledgeOcrPublishMode.Correction, "old-hash", 1, "sha");
        oldTask.Id = _idGenerator.NextId();
        await _fsql.Insert(oldTask).ExecuteAffrowsAsync();

        var service = CreateService();
        var context = await service.LoadAsync(knowledge.Id, document.Id);
        await service.SavePageAsync(context, 1, 1,
        [
            new ProofreadItemBo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginLineIds = ["g0l0"],
                Text = "发布文本",
                Left = 1,
                Top = 2,
                Right = 90,
                Bottom = 20
            }
        ]);

        var publishContext = await service.LoadAsync(knowledge.Id, document.Id);
        var published = await service.PublishAsync(publishContext, 1);
        Assert.True(published.TaskId > 0);
        var tasks = await _fsql.Select<AiKnowledgeOcrPublishTask>().Where(a => a.DocumentId == document.Id)
            .OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, tasks.Count);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Superseded, tasks[0].Status);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Pending, tasks[1].Status);
        var row = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Pending, row!.ProofreadSyncStatus);
        // 发布即生效：普通重跑靠 IsActive 判定已发布载荷可参与页内合并。
        var savedCorrection = await _correctionStore.GetCorrectionAsync(document.Id);
        Assert.True(savedCorrection!.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(savedCorrection.PublishedJson));
    }

    [Fact]
    public async Task 发布后的校对稿应可被重跑适用性判定加载()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var snapshot = await AddSnapshotAsync(knowledge.Id, document);
        var service = CreateService();
        var context = await service.LoadAsync(knowledge.Id, document.Id);
        await service.SavePageAsync(context, 1, 1,
        [
            new ProofreadItemBo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginLineIds = ["g0l0"],
                Text = "发布文本",
                Left = 1,
                Top = 2,
                Right = 90,
                Bottom = 20
            }
        ]);
        var publishContext = await service.LoadAsync(knowledge.Id, document.Id);
        await service.PublishAsync(publishContext, 1);

        var source = new AiKnowledgeOcrProofreadSource(_snapshotStore, _correctionStore);
        var applicable = await source.LoadApplicableAsync(document.Id, document.OssId, snapshot.SourceSha256);
        Assert.NotNull(applicable);
        Assert.Equal(snapshot.Id, applicable!.Snapshot.Id);
    }

    [Fact]
    public async Task 发布后标记已核对应保持生效态而不回退草稿()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var snapshot = await AddSnapshotAsync(knowledge.Id, document);
        var service = CreateService();
        var context = await service.LoadAsync(knowledge.Id, document.Id);
        await service.SavePageAsync(context, 1, 1,
        [
            new ProofreadItemBo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginLineIds = ["g0l0"],
                Text = "发布文本",
                Left = 1,
                Top = 2,
                Right = 90,
                Bottom = 20
            }
        ]);
        var publishContext = await service.LoadAsync(knowledge.Id, document.Id);
        await service.PublishAsync(publishContext, 1);
        var afterPublish = await service.LoadAsync(knowledge.Id, document.Id);
        var saved = await service.MarkReviewedAsync(afterPublish, 1, afterPublish.Correction!.Version ?? 1, true);

        Assert.Equal(AiKnowledgeProofreadStatus.Active, saved.ProofreadStatus);
        Assert.False(AiKnowledgeProofreadState.HasUnpublishedDraft(await _correctionStore.GetCorrectionAsync(document.Id)));
        var row = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeProofreadStatus.Active, row!.ProofreadStatus);
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Pending, row.ProofreadSyncStatus);
        Assert.NotNull(snapshot);
    }

    [Fact]
    public async Task 列表校对更新中只按未终结任务判定而非启用标记()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        await AddSnapshotAsync(knowledge.Id, document);
        var service = CreateService();
        var context = await service.LoadAsync(knowledge.Id, document.Id);
        await service.SavePageAsync(context, 1, 1,
        [
            new ProofreadItemBo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginLineIds = ["g0l0"],
                Text = "发布文本",
                Left = 1,
                Top = 2,
                Right = 90,
                Bottom = 20
            }
        ]);
        var publishContext = await service.LoadAsync(knowledge.Id, document.Id);
        await service.PublishAsync(publishContext, 1);

        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.CanAccessAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        var knowledgeStore = Substitute.For<IAiKnowledgeStore>();
        knowledgeStore.GetAsync(knowledge.Id, Arg.Any<CancellationToken>()).Returns(knowledge);
        var handler = new GetAiKnowledgeDocumentsQueryHandler(_fsql, knowledgeStore, guard,
            _snapshotStore, _publishTaskStore, Substitute.For<IDocumentDownloadAccessReader>());

        var pending = await handler.Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        Assert.True(Assert.Single(pending.Rows, row => row.Id == document.Id).HasActiveProofread);

        await _fsql.Update<AiKnowledgeOcrPublishTask>()
            .Set(a => a.Status, AiKnowledgeOcrPublishTaskStatus.Succeeded)
            .Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync();
        var done = await handler.Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        var row = Assert.Single(done.Rows, item => item.Id == document.Id);
        Assert.False(row.HasActiveProofread);
        Assert.True(await _correctionStore.GetCorrectionAsync(document.Id) is { IsActive: true });
    }

    [Fact]
    public async Task 重跑未保留校对时应清空草稿并把待处理任务置为已取代()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var snapshot = await AddSnapshotAsync(knowledge.Id, document);
        var correction = CreateCorrection(knowledge.Id, document, snapshot);
        correction.IsActive = true;
        correction.DraftJson = AiKnowledgeOcrCorrection.EmptyPayload;
        await _fsql.Insert(correction).ExecuteAffrowsAsync();
        var task = AiKnowledgeOcrPublishTask.Create(document.Id, knowledge.Id, correction.Id, 1,
            AiKnowledgeOcrPublishMode.Correction, "hash", 1, "sha");
        task.Id = _idGenerator.NextId();
        await _fsql.Insert(task).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.ProofreadStatus, AiKnowledgeProofreadStatus.Active)
            .Set(a => a.ProofreadSyncStatus, AiKnowledgeProofreadSyncStatus.Idle)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        Assert.True(await _documentStore.ReprocessAsync(knowledge.Id, document.Id,
            AiKnowledgeOcrMode.Default, _now, keepProofread: false));

        Assert.Null(await _correctionStore.GetCorrectionAsync(document.Id));
        var superseded = await _publishTaskStore.GetTaskAsync(task.Id);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Superseded, superseded!.Status);
        var row = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeProofreadStatus.None, row!.ProofreadStatus);
    }

    [Fact]
    public async Task 重跑保留校对时应维持草稿但旧任务因换代次失效()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var snapshot = await AddSnapshotAsync(knowledge.Id, document);
        var correction = CreateCorrection(knowledge.Id, document, snapshot);
        correction.IsActive = true;
        await _fsql.Insert(correction).ExecuteAffrowsAsync();
        var task = AiKnowledgeOcrPublishTask.Create(document.Id, knowledge.Id, correction.Id, 1,
            AiKnowledgeOcrPublishMode.Correction, "hash", 1, "sha");
        task.Id = _idGenerator.NextId();
        await _fsql.Insert(task).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.ProofreadStatus, AiKnowledgeProofreadStatus.Active)
            .Set(a => a.ProofreadSyncStatus, AiKnowledgeProofreadSyncStatus.Idle)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        Assert.True(await _documentStore.ReprocessAsync(knowledge.Id, document.Id,
            AiKnowledgeOcrMode.Default, _now, keepProofread: true));

        // 保留的是校对稿与生效标记；基于旧基线的待执行任务随换代次一并失效。
        Assert.NotNull(await _correctionStore.GetCorrectionAsync(document.Id));
        var superseded = await _publishTaskStore.GetTaskAsync(task.Id);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Superseded, superseded!.Status);
        var row = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeProofreadStatus.Active, row!.ProofreadStatus);
    }

    [Fact]
    public async Task 快照应按代次追加并支持按主键回溯旧基线()
    {
        var (knowledge, document) = await AddReadyDocumentAsync();
        var first = BuildSnapshot(knowledge.Id, document, "sha-1");
        await _snapshotStore.SaveSnapshotAsync(first, null);
        var firstId = first.Id;

        var second = BuildSnapshot(knowledge.Id, document, "sha-2");
        await _snapshotStore.SaveSnapshotAsync(second, 1);

        Assert.Equal(2, await _fsql.Select<AiKnowledgeOcrSnapshot>()
            .Where(a => a.DocumentId == document.Id).CountAsync());
        var old = await _snapshotStore.GetSnapshotByIdAsync(firstId);
        Assert.Equal("sha-1", old!.SourceSha256);
        Assert.Equal("sha-2", (await _snapshotStore.GetSnapshotAsync(document.Id))!.SourceSha256);

        // 期望版本过期时不得静默覆盖新代次。
        var stale = BuildSnapshot(knowledge.Id, document, "sha-3");
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => _snapshotStore.SaveSnapshotAsync(stale, 1));
    }

    private AiKnowledgeProofreadDraftService CreateService()
        => new(_documentStore, _snapshotStore, _correctionStore, _publishTaskStore,
            new FixedTimeProvider(_now), Options.Create(new AiRagOptions()));

    private async Task<(AiKnowledgeBase Knowledge, AiKnowledgeDocument Document)> AddReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeBase.Create("校对测试库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = _idGenerator.NextId();
        knowledge.CreateDept = 100;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 1000, "校对.txt", "text/plain",
            10, 1, $"T{Guid.NewGuid():N}");
        document.Id = knowledge.Id + 2000;
        await _documentStore.AddDocumentAsync(document);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        return (knowledge, document);
    }

    private async Task<AiKnowledgeOcrSnapshot> AddSnapshotAsync(long knowledgeId, AiKnowledgeDocument document)
    {
        var snapshot = BuildSnapshot(knowledgeId, document, $"sha-{Guid.NewGuid():N}");
        await _snapshotStore.SaveSnapshotAsync(snapshot, null);
        return snapshot;
    }

    private AiKnowledgeOcrCorrection CreateCorrection(long knowledgeId, AiKnowledgeDocument document,
        AiKnowledgeOcrSnapshot snapshot)
    {
        var correction = AiKnowledgeOcrCorrection.Create(document.Id, knowledgeId, snapshot.Id,
            snapshot.BaselineHash, snapshot.SourceSha256);
        correction.Id = _idGenerator.NextId();
        correction.Version = 1;
        return correction;
    }

    private static AiKnowledgeOcrSnapshot BuildSnapshot(long knowledgeId, AiKnowledgeDocument document,
        string sourceSha256)
        => AiKnowledgeOcrSnapshot.Create(document.Id, knowledgeId, document.OssId, sourceSha256,
            "local", AiKnowledgeOcrMode.Default, 1, PagesJson, GroupsJson,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(sourceSha256))).ToLowerInvariant(),
            1, 1, sectionPropsJson: SectionPropsJson);

    private static IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> ProofreadJsonDecode(string json)
        => ProofreadJson.DecodePayload(json);

    private const string PagesJson =
        """[{"page":1,"width":100,"height":200}]""";

    private const string GroupsJson =
        """[{"groupIndex":0,"page":1,"sourceKind":"ocr","sectionKind":"paragraph","hasTableHtml":false,"locked":false,"anchorTop":10,"lines":[{"lineId":"g0l0","text":"原文","left":1,"top":2,"right":90,"bottom":20,"score":0.5}]}]""";

    private const string SectionPropsJson =
        """[{"text":"原文","heading":null,"headingLevel":null,"page":1,"html":null,"top":10,"left":1,"confidence":0.5,"kind":"paragraph","regionLabel":null,"semanticDescription":null,"hasTableHtml":false}]""";

    private sealed class SequentialIdGenerator : IIdGenerator
    {
        private long _next = 700_000_000_000_000_000;

        public long NextId() => Interlocked.Increment(ref _next);
    }

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
