using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Runtime.InteropServices;
namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeDocumentStoreSqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_document_store_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeStore _store;
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    public AiKnowledgeDocumentStoreSqliteTests()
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
        // 与生产（FreeSqlConfigurator）一致：注册 del_flag 逻辑删除全局过滤器，软删语义依赖它。
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        _documentStore = new AiKnowledgeDocumentStore(_fsql, new FixedTimeProvider(_now), queryScope,
            outboxWriter, Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
        _store = new AiKnowledgeStore(_fsql, new FixedTimeProvider(_now), queryScope, outboxWriter,
            Options.Create(new AiRagOptions()));
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 导入应只处理启用知识库且重复事件幂等()
    {
        var enabled = await AddKnowledgeAsync();
        var disabled = await AddKnowledgeAsync();
        await _fsql.Update<AiKnowledgeBase>().Set(a => a.Status, AiKnowledgeStatus.Disabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(900, Arg.Any<CancellationToken>()).Returns(true);
        var documentStore = CreateDocumentStore(guard);
        var request = new DocumentImportToKnowledgeRequestedEvent(900, 1900, "文档.txt", "text/plain", 10,
            [enabled.Id, disabled.Id, enabled.Id], 1);

        Assert.Equal(1, await documentStore.ImportDocumentAsync(request, TestCodeAsync, _now));
        Assert.Equal(0, await documentStore.ImportDocumentAsync(request, TestCodeAsync, _now));

        var rows = await _fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.SourceDocumentId == 900).ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(enabled.Id, row.KnowledgeId);
        Assert.Equal(1900, row.OssId);
        Assert.False(string.IsNullOrWhiteSpace(row.Code));
        await guard.Received(2).LockAvailableAsync(900, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档无法锁定时应跳过导入且不产生引用()
    {
        var knowledge = await AddKnowledgeAsync();
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(901, Arg.Any<CancellationToken>()).Returns(false);
        var documentStore = CreateDocumentStore(guard);
        var request = new DocumentImportToKnowledgeRequestedEvent(901, 1901, "文档.txt", "text/plain", 10,
            [knowledge.Id], 1);

        Assert.Equal(0, await documentStore.ImportDocumentAsync(request, TestCodeAsync, _now));
        Assert.Equal(0, await _fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.SourceDocumentId == 901).CountAsync());
    }

    [Fact]
    public async Task 待索引扫描只返回启用且未软删知识库的文档()
    {
        var enabled = await AddKnowledgeAsync();
        var disabled = await AddKnowledgeAsync();
        var deleted = await AddKnowledgeAsync();
        await _fsql.Update<AiKnowledgeBase>().Set(a => a.Status, AiKnowledgeStatus.Disabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeBase>().Set(a => a.DelFlag, "1")
            .Where(a => a.Id == deleted.Id).ExecuteAffrowsAsync();
        var enabledDocument = await AddDocumentAsync(enabled.Id);
        var disabledDocument = await AddDocumentAsync(disabled.Id);
        var deletedDocument = await AddDocumentAsync(deleted.Id);

        var scanned = await _documentStore.GetPendingDocumentIdsAsync(100, _now);

        Assert.Contains(enabledDocument.Id, scanned);
        Assert.DoesNotContain(disabledDocument.Id, scanned);
        Assert.DoesNotContain(deletedDocument.Id, scanned);

        // 重新启用后无需人工重试：停用期间保留的 Pending 行自动回到扫描结果。
        await _fsql.Update<AiKnowledgeBase>().Set(a => a.Status, AiKnowledgeStatus.Enabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        Assert.Contains(disabledDocument.Id, await _documentStore.GetPendingDocumentIdsAsync(100, _now));
    }

    [Fact]
    public async Task 待索引扫描应跳过租约未过期的处理中文档()
    {
        var knowledge = await AddKnowledgeAsync();
        var expired = await AddDocumentAsync(knowledge.Id);
        var leased = AiKnowledgeDocument.Create(knowledge.Id, 1999, "租约中.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        leased.Id = 1999;
        leased.Status = AiKnowledgeDocumentStatus.Processing;
        leased.LeaseUntil = _now.AddMinutes(5);
        await _documentStore.AddDocumentAsync(leased);
        var expiredProcessing = AiKnowledgeDocument.Create(knowledge.Id, 1998, "已过期.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        expiredProcessing.Id = 1998;
        expiredProcessing.Status = AiKnowledgeDocumentStatus.Processing;
        expiredProcessing.LeaseUntil = _now.AddMinutes(-5);
        await _documentStore.AddDocumentAsync(expiredProcessing);

        var scanned = await _documentStore.GetPendingDocumentIdsAsync(100, _now);

        Assert.Contains(expired.Id, scanned);
        Assert.Contains(expiredProcessing.Id, scanned);
        Assert.DoesNotContain(leased.Id, scanned);
    }

    [Fact]
    public async Task 同一知识库应能并存多篇直传文档且源文档标识落库为空()
    {
        var knowledge = await AddKnowledgeAsync();
        var first = AiKnowledgeDocument.Create(knowledge.Id, 7001, "直传一.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        first.Id = 9001;
        var second = AiKnowledgeDocument.Create(knowledge.Id, 7002, "直传二.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        second.Id = 9002;

        // 修复前：唯一索引 uk_ai_knowledge_document_source(source_document_id,knowledge_id) 会把
        // 两条 source_document_id=0 的记录判成重复，第二条插入直接抛 SQLite Error 19。
        await _documentStore.AddDocumentAsync(first);
        await _documentStore.AddDocumentAsync(second);

        var rows = await _fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == knowledge.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Null(row.SourceDocumentId));
    }

    [Fact]
    public async Task 直传OSS列表应只包含直传文档()
    {
        var knowledge = await AddKnowledgeAsync();
        var direct = AiKnowledgeDocument.Create(knowledge.Id, 7003, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        direct.Id = 9003;
        await _documentStore.AddDocumentAsync(direct);
        await ImportAsync(knowledge.Id, 910, 7900);

        var ossIds = await _documentStore.ListDirectDocumentOssIdsAsync(knowledge.Id);

        Assert.Equal([7003L], ossIds);
    }

    [Fact]
    public async Task 媒体对象清单应含逻辑删除文档并对非法元数据留痕()
    {
        var knowledge = await AddKnowledgeAsync();
        var direct = AiKnowledgeDocument.Create(knowledge.Id, 7005, "邮件.eml", "message/rfc822", 10, 1,
            $"T{Guid.NewGuid():N}");
        direct.Id = 9005;
        direct.MediaMetaJson = new AiKnowledgeMediaMeta(AiKnowledgeMediaMeta.CurrentSchemaVersion,
            [new AiKnowledgeAttachmentMeta("架构图.png", 3, "sha256", 8100, "image/png")], [8200, 8200]).ToJson();
        await _documentStore.AddDocumentAsync(direct);
        var deleted = AiKnowledgeDocument.Create(knowledge.Id, 7006, "旧.eml", "message/rfc822", 10, 1,
            $"T{Guid.NewGuid():N}");
        deleted.Id = 9006;
        deleted.MediaMetaJson = new AiKnowledgeMediaMeta(AiKnowledgeMediaMeta.CurrentSchemaVersion,
            [], [8300]).ToJson();
        await _documentStore.AddDocumentAsync(deleted);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.DelFlag, "1")
            .Where(a => a.Id == deleted.Id).ExecuteAffrowsAsync();
        var broken = AiKnowledgeDocument.Create(knowledge.Id, 7007, "坏.json", "application/json", 10, 1,
            $"T{Guid.NewGuid():N}");
        broken.Id = 9007;
        broken.MediaMetaJson = "{截断的非法 JSON";
        await _documentStore.AddDocumentAsync(broken);

        var media = await _documentStore.ListKnowledgeMediaOssIdsAsync(knowledge.Id);

        Assert.Equal([8100L, 8200L, 8300L], media.OssIds);
        Assert.Equal([9007L], media.UnparsedDocumentIds);
    }

    [Fact]
    public async Task 导入状态与引用查询不应把直传文档当成文档中心文件()
    {
        var knowledge = await AddKnowledgeAsync();
        var direct = AiKnowledgeDocument.Create(knowledge.Id, 7004, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        direct.Id = 9004;
        await _documentStore.AddDocumentAsync(direct);
        await ImportAsync(knowledge.Id, 911, 7901);
        var reader = new AiKnowledgeDocumentImportReader(_fsql);

        var status = Assert.Single(await reader.GetByDocumentIdsAsync([911]));
        Assert.Equal(911, status.DocumentId);
        Assert.Equal(knowledge.Id, status.KnowledgeId);

        // 直传文档没有源文档号：即便调用方拿 0 来查（历史哨兵值），也不应命中任何行。
        Assert.Empty(await reader.GetByDocumentIdsAsync([0]));
        Assert.False(await new AiKnowledgeDocumentReferenceReader(_fsql).HasReferenceAsync(0));
        Assert.True(await new AiKnowledgeDocumentReferenceReader(_fsql).HasReferenceAsync(911));
    }

    [Fact]
    public async Task 删除文档应为逻辑删除且列表与详情不再返回该文档()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();

        Assert.True(await _documentStore.DeleteDocumentAsync(knowledge.Id, document.Id));

        // 行保留（逻辑删除）：del_flag='1'，但普通查询因全局过滤器读不到。
        var raw = await _fsql.Select<AiKnowledgeDocument>().DisableGlobalFilter()
            .Where(a => a.Id == document.Id).FirstAsync();
        Assert.NotNull(raw);
        Assert.Equal("1", raw!.DelFlag);
        Assert.Null(await _documentStore.GetDocumentAsync(document.Id));

        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, _store, guard,
                Substitute.For<IAiKnowledgeOcrSnapshotStore>(),
                Substitute.For<IAiKnowledgeOcrPublishTaskStore>(),
                Substitute.For<IDocumentDownloadAccessReader>())
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        Assert.DoesNotContain(documents.Rows, row => row.Id == document.Id);
    }

    [Fact]
    public async Task 分段页内坐标应随分段持久化往返()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var vector = MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray();
        var chunk = AiKnowledgeChunk.Create(document.Id, row.Id, 1, "坐标片段", 2, vector,
            page: 2, top: 133.5, left: 60.25);
        chunk.Id = row.Id + 9000;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();

        var loaded = await _fsql.Select<AiKnowledgeChunk>().Where(a => a.Id == chunk.Id).FirstAsync();
        Assert.Equal(2, loaded.Page);
        Assert.Equal(133.5, loaded.Top);
        Assert.Equal(60.25, loaded.Left);

        // 无页内坐标的历史分段读写不受影响
        var plain = AiKnowledgeChunk.Create(document.Id, row.Id, 2, "无坐标片段", 2, vector);
        plain.Id = row.Id + 9001;
        await _fsql.Insert(plain).ExecuteAffrowsAsync();
        var loadedPlain = await _fsql.Select<AiKnowledgeChunk>().Where(a => a.Id == plain.Id).FirstAsync();
        Assert.Null(loadedPlain.Top);
        Assert.Null(loadedPlain.Left);
    }

    [Fact]
    public async Task 直传落库应登记索引请求集成事件()
    {
        var knowledge = await AddKnowledgeAsync();
        var document = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 5000, "事件.txt", "text/plain", 10,
            1, $"T{Guid.NewGuid():N}");
        document.Id = knowledge.Id + 6000;

        var events = await CaptureDomainEventsAsync(() => _documentStore.AddDocumentAsync(document));

        var requested = Assert.IsType<AiKnowledgeIndexRequestedEvent>(Assert.Single(events));
        Assert.Equal(document.Id, requested.DocumentId);
        Assert.IsAssignableFrom<IIntegrationEvent>(requested);
    }

    [Fact]
    public async Task 重跑应登记索引请求集成事件()
    {
        var knowledge = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(knowledge.Id);

        var events = await CaptureDomainEventsAsync(() =>
            _documentStore.ReprocessAsync(knowledge.Id, document.Id, AiKnowledgeOcrMode.Default, _now));

        var requested = Assert.IsType<AiKnowledgeIndexRequestedEvent>(Assert.Single(events));
        Assert.Equal(document.Id, requested.DocumentId);
    }

    [Fact]
    public async Task 导入应为每篇新文档登记索引请求集成事件()
    {
        var knowledge = await AddKnowledgeAsync();
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(920, Arg.Any<CancellationToken>()).Returns(true);
        var documentStore = CreateDocumentStore(guard);
        var request = new DocumentImportToKnowledgeRequestedEvent(920, 7920, "导入.txt", "text/plain", 10,
            [knowledge.Id], 1);

        var events = await CaptureDomainEventsAsync(() =>
            documentStore.ImportDocumentAsync(request, TestCodeAsync, _now));

        var row = await _fsql.Select<AiKnowledgeDocument>().Where(a => a.SourceDocumentId == 920).FirstAsync();
        var requested = Assert.IsType<AiKnowledgeIndexRequestedEvent>(Assert.Single(events));
        Assert.Equal(row.Id, requested.DocumentId);
    }

    [Fact]
    public async Task 兜底扫描应按最小滞留时长过滤新文档()
    {
        var knowledge = await AddKnowledgeAsync();
        var fresh = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 8001, "新文档.txt", "text/plain", 10,
            1, $"T{Guid.NewGuid():N}");
        fresh.Id = knowledge.Id + 8002;
        await _documentStore.AddDocumentAsync(fresh);
        var stale = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 8003, "滞留文档.txt", "text/plain", 10,
            1, $"T{Guid.NewGuid():N}");
        stale.Id = knowledge.Id + 8004;
        await _documentStore.AddDocumentAsync(stale);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.UpdateTime, _now.AddSeconds(-120))
            .Where(a => a.Id == stale.Id).ExecuteAffrowsAsync();

        // 不带滞留阈值：两者都在扫描范围。
        var all = await _documentStore.GetPendingDocumentIdsAsync(100, _now);
        Assert.Contains(fresh.Id, all);
        Assert.Contains(stale.Id, all);

        // 兜底阈值 60s：刚落库的 fresh 已由事件驱动即时派发，不应被兜底轮询抢走。
        var fallback = await _documentStore.GetPendingDocumentIdsAsync(100, _now, 60);
        Assert.DoesNotContain(fresh.Id, fallback);
        Assert.Contains(stale.Id, fallback);
    }

    [Fact]
    public async Task 兜底扫描应拾取从未更新且创建已超时的待处理文档()
    {
        var knowledge = await AddKnowledgeAsync();
        var fresh = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 8101, "刚上传.txt", "text/plain", 10,
            1, $"T{Guid.NewGuid():N}");
        fresh.Id = knowledge.Id + 8102;
        fresh.CreateTime = _now;
        await _documentStore.AddDocumentAsync(fresh);
        var stale = AiKnowledgeDocument.Create(knowledge.Id, knowledge.Id + 8103, "滞留未更新.txt", "text/plain", 10,
            1, $"T{Guid.NewGuid():N}");
        stale.Id = knowledge.Id + 8104;
        stale.CreateTime = _now.AddSeconds(-120);
        await _documentStore.AddDocumentAsync(stale);

        var fallback = await _documentStore.GetPendingDocumentIdsAsync(100, _now, 60);

        Assert.Null(stale.UpdateTime);
        Assert.DoesNotContain(fresh.Id, fallback);
        Assert.Contains(stale.Id, fallback);
    }

    [Fact]
    public async Task 兜底扫描应在滞留过滤下仍回收过期处理中文档()
    {
        var knowledge = await AddKnowledgeAsync();
        var leased = AiKnowledgeDocument.Create(knowledge.Id, 1999, "租约中.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        leased.Id = knowledge.Id + 7000;
        leased.Status = AiKnowledgeDocumentStatus.Processing;
        leased.LeaseUntil = _now.AddMinutes(5);
        await _documentStore.AddDocumentAsync(leased);
        var expired = AiKnowledgeDocument.Create(knowledge.Id, 1998, "已过期.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        expired.Id = knowledge.Id + 7001;
        expired.Status = AiKnowledgeDocumentStatus.Processing;
        expired.LeaseUntil = _now.AddMinutes(-5);
        await _documentStore.AddDocumentAsync(expired);

        var fallback = await _documentStore.GetPendingDocumentIdsAsync(100, _now, 60);

        Assert.DoesNotContain(leased.Id, fallback);
        Assert.Contains(expired.Id, fallback);
    }

    private AiKnowledgeDocumentStore CreateDocumentStore(IDocumentKnowledgeImportGuard? guard = null)
        => new(_fsql, new FixedTimeProvider(_now),
            new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
                Substitute.For<IAiKnowledgeAccessGuard>()),
            new AiKnowledgeVectorOutboxWriter(_fsql),
            guard ?? Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));

    private async Task ImportAsync(long knowledgeId, long sourceDocumentId, long ossId)
    {
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(sourceDocumentId, Arg.Any<CancellationToken>()).Returns(true);
        var documentStore = CreateDocumentStore(guard);
        var request = new DocumentImportToKnowledgeRequestedEvent(sourceDocumentId, ossId, "导入.txt", "text/plain", 10,
            [knowledgeId], 1);

        Assert.Equal(1, await documentStore.ImportDocumentAsync(request, TestCodeAsync, _now));
    }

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

    private static async Task<IReadOnlyList<IDomainEvent>> CaptureDomainEventsAsync(Func<Task> action)
    {
        var registry = new AggregateEventRegistry();
        var previous = AggregateEventRegistry.Install(registry);
        try
        {
            await action();
            return registry.TakeDomainEvents();
        }
        finally
        {
            AggregateEventRegistry.Restore(previous);
        }
    }

    private static Task<string> TestCodeAsync(CancellationToken _)
        => Task.FromResult($"T{Guid.NewGuid():N}");

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
