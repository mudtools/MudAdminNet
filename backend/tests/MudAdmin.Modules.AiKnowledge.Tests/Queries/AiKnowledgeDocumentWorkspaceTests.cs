using FreeSql;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Queries;

/// <summary>
/// 治理端文档工作台：服务端分页/筛选、摘要计数口径、批量操作护栏。
/// 权限裁决用替身隔离（真实守卫的行为由 AiKnowledgeCatalogQueryTests 覆盖）。
/// </summary>
public sealed class AiKnowledgeDocumentWorkspaceTests : IDisposable
{
    private const long OwnerId = 7;
    private const long KnowledgeId = 1001;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_workspace_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    /// <summary>文档主键非自增（映射为 <c>IsIdentity(false)</c>），单测需自行分配。</summary>
    private long _documentIdSeed = 5000;

    public AiKnowledgeDocumentWorkspaceTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    // 分页与筛选

    [Fact]
    public async Task 文档分页应默认返回二十条并给出总数()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(60);

        var page = await HandleDocumentsAsync(new PageQuery());

        Assert.Equal(20, page.Rows.Count);
        Assert.Equal(60, page.Total);
    }

    [Fact]
    public async Task 知识库列表Ids过滤应只返回指定库()
    {
        await SeedKnowledgeAsync();
        var other = AiKnowledgeBase.Create("其他知识库", null, "embedding", OwnerId, $"T{Guid.NewGuid():N}");
        other.Id = KnowledgeId + 1;
        await _fsql.Insert(other).ExecuteAffrowsAsync();

        var page = await HandleListPageAsync([other.Id]);

        Assert.Equal(1, page.Total);
        Assert.Equal(other.Id, Assert.Single(page.Rows).Id);
    }

    [Fact]
    public async Task 文档分页页大小应受上限约束()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(260);

        var page = await HandleDocumentsAsync(new PageQuery { PageSize = 500 });

        Assert.Equal(200, page.Rows.Count);
        Assert.Equal(260, page.Total);
    }

    [Fact]
    public async Task 文档分页关键词应去空白后匹配文件名()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(5, namePrefix: "报表");

        var page = await HandleDocumentsAsync(new PageQuery(), keyword: "  报表  ");

        Assert.Equal(5, page.Total);
        Assert.All(page.Rows, row => Assert.Contains("报表", row.FileName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 文档分页超长关键词应被拒绝()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(1);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            HandleDocumentsAsync(new PageQuery(), keyword: new string('a', 65)));

        Assert.Contains("关键词不能超过", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 文档分页应按状态精确筛选()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(2);
        var failed = await InsertDocumentAsync("失败.md", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed);

        var page = await HandleDocumentsAsync(new PageQuery(), status: AiKnowledgeDocumentStatus.Failed);

        Assert.Equal(1, page.Total);
        Assert.Equal(failed.Id, page.Rows.First().Id);
    }

    [Fact]
    public async Task 文档分页应按向量同步状态精确筛选()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(2);
        var vectorFailed = await InsertDocumentAsync("向量失败.md", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Failed);
        var syncing = await InsertDocumentAsync("同步中.md", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Syncing);

        var failedPage = await HandleDocumentsAsync(new PageQuery(),
            vectorSyncStatus: AiKnowledgeVectorSyncStatus.Failed);
        var syncingPage = await HandleDocumentsAsync(new PageQuery(),
            vectorSyncStatus: AiKnowledgeVectorSyncStatus.Syncing);

        Assert.Equal(vectorFailed.Id, Assert.Single(failedPage.Rows).Id);
        Assert.Equal(syncing.Id, Assert.Single(syncingPage.Rows).Id);
    }

    [Fact]
    public async Task 仅看失败应同时命中解析失败与向量失败且忽略其他筛选()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(1, namePrefix: "就绪");
        var parseFailed = await InsertDocumentAsync("解析失败.md", AiKnowledgeDocumentStatus.Failed,
            AiKnowledgeVectorSyncStatus.Failed);
        var vectorFailed = await InsertDocumentAsync("向量失败.md", AiKnowledgeDocumentStatus.Ready,
            AiKnowledgeVectorSyncStatus.Failed);

        var page = await HandleDocumentsAsync(new PageQuery(), onlyFailed: true,
            status: AiKnowledgeDocumentStatus.Ready);

        Assert.Equal(2, page.Total);
        Assert.Contains(page.Rows, row => row.Id == parseFailed.Id);
        Assert.Contains(page.Rows, row => row.Id == vectorFailed.Id);
    }

    [Fact]
    public async Task 无查询权限时文档分页返回空页而不抛异常()
    {
        await SeedKnowledgeAsync();
        await SeedDocumentsAsync(3);

        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.CanAccessAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var page = await HandleDocumentsAsync(new PageQuery(), guard: guard);

        Assert.Empty(page.Rows);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task 库不存在时文档分页返回空页()
    {
        var page = await HandleDocumentsAsync(new PageQuery(), knowledgeId: 999_999);

        Assert.Empty(page.Rows);
        Assert.Equal(0, page.Total);
    }

    // 工作台摘要

    [Fact]
    public async Task 工作台摘要计数应与列表页三计数完全一致()
    {
        await SeedKnowledgeAsync();
        await InsertDocumentAsync("就绪1.md", AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Synced);
        await InsertDocumentAsync("就绪2.md", AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Synced);
        // 本地就绪但向量仍在同步：既计入就绪也计入同步中（既有口径允许重叠）
        await InsertDocumentAsync("向量中.md", AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Syncing);
        await InsertDocumentAsync("待处理.md", AiKnowledgeDocumentStatus.Pending, AiKnowledgeVectorSyncStatus.Pending);
        await InsertDocumentAsync("解析失败.md", AiKnowledgeDocumentStatus.Failed, AiKnowledgeVectorSyncStatus.Failed);
        await InsertDocumentAsync("向量失败.md", AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Failed);

        var workspace = await HandleWorkspaceAsync();
        var listRow = await HandleListAsync();

        Assert.NotNull(workspace);
        Assert.Equal(listRow.DocumentCount, workspace!.DocumentCount);
        Assert.Equal(listRow.ReadyDocumentCount, workspace.ReadyDocumentCount);
        Assert.Equal(listRow.FailedDocumentCount, workspace.FailedDocumentCount);
        Assert.Equal(listRow.SyncingDocumentCount, workspace.SyncingDocumentCount);

        Assert.Equal(6, workspace.DocumentCount);
        Assert.Equal(4, workspace.ReadyDocumentCount);
        Assert.Equal(2, workspace.FailedDocumentCount);
        Assert.Equal(2, workspace.SyncingDocumentCount);
    }

    [Fact]
    public async Task 工作台进度快照只含活跃文档且携带阶段与取消标志()
    {
        await SeedKnowledgeAsync();
        var processing = await InsertDocumentAsync("处理中.md", AiKnowledgeDocumentStatus.Processing,
            AiKnowledgeVectorSyncStatus.Pending);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.IndexStage, AiKnowledgeIndexProgress.StageEmbedding)
            .Set(a => a.IndexProgress, 42)
            .Set(a => a.CancelRequested, true)
            .Where(a => a.Id == processing.Id).ExecuteAffrowsAsync();
        await InsertDocumentAsync("已取消.md", AiKnowledgeDocumentStatus.Cancelled,
            AiKnowledgeVectorSyncStatus.Pending);
        await InsertDocumentAsync("就绪.md", AiKnowledgeDocumentStatus.Ready, AiKnowledgeVectorSyncStatus.Synced);

        var workspace = await HandleWorkspaceAsync();

        var snapshot = Assert.Single(workspace!.IndexingDocuments);
        Assert.Equal(processing.Id, snapshot.Id);
        Assert.Equal("处理中.md", snapshot.FileName);
        Assert.Equal(AiKnowledgeIndexProgress.StageEmbedding, snapshot.IndexStage);
        Assert.Equal(42, snapshot.IndexProgress);
        Assert.True(snapshot.CancelRequested);
        // 已取消是终态：向量位虽回落到 Pending，也不能计入「同步中」或进度快照。
        Assert.Equal(1, workspace.SyncingDocumentCount);
    }

    [Fact]
    public async Task 工作台摘要对不存在库返回空()
    {
        var workspace = await HandleWorkspaceAsync(999_999);

        Assert.Null(workspace);
    }

    [Fact]
    public async Task 工作台摘要对无查询权限的账号返回空()
    {
        await SeedKnowledgeAsync();

        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.GetCapabilitiesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeCapabilities>
            {
                [KnowledgeId] = new(false, false, false, false)
            });
        var workspace = await HandleWorkspaceAsync(guard: guard);

        Assert.Null(workspace);
    }

    // 批量护栏

    [Fact]
    public void 批量入参应去重排序并拒绝空集合()
    {
        Assert.Equal([5L, 6L], AiKnowledgeBatchGuards.Normalize([6L, 5L, 5L]));
        Assert.Throws<ServiceException>(() => AiKnowledgeBatchGuards.Normalize([]));
        Assert.Throws<ServiceException>(() => AiKnowledgeBatchGuards.Normalize(null));
    }

    [Fact]
    public void 批量入参应拒绝超过一百条()
    {
        var ids = Enumerable.Range(1, AiKnowledgeBatchGuards.MaxBatchSize + 1).Select(index => (long)index).ToArray();

        var error = Assert.Throws<ServiceException>(() => AiKnowledgeBatchGuards.Normalize(ids));

        Assert.Contains("单次最多操作", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 批量命令必须显式退出默认事务_否则整批会被单条失败回滚()
    {
        Assert.True(typeof(MudAdmin.Api.Contracts.Commands.INonTransactionalCommand)
            .IsAssignableFrom(typeof(BatchReprocessAiKnowledgeDocumentsCommand)));
        Assert.True(typeof(MudAdmin.Api.Contracts.Commands.INonTransactionalCommand)
            .IsAssignableFrom(typeof(BatchRemoveAiKnowledgeDocumentsCommand)));
    }

    [Fact]
    public async Task 批量执行应部分成功并逐条留痕()
    {
        var result = await AiKnowledgeBatchRunner.RunAsync([1L, 2L, 3L], (id, _) => id switch
        {
            1 => ValueTask.FromResult(true),
            2 => ValueTask.FromResult(false),
            _ => throw new DomainException("文档正在索引中，不能重复提交")
        }, CancellationToken.None);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(2, result.Failures.Count);
        Assert.Contains(result.Failures, failure => failure.DocumentId == 2
                                                    && failure.Reason == AiKnowledgeBatchRunner.NotFoundReason);
        Assert.Contains(result.Failures, failure => failure.DocumentId == 3
                                                    && failure.Reason.Contains("正在索引", StringComparison.Ordinal));
    }

    // 夹具

    private async Task SeedKnowledgeAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", OwnerId, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
    }

    private async Task SeedDocumentsAsync(int count, string namePrefix = "文件")
    {
        var documents = Enumerable.Range(1, count).Select(index =>
        {
            var document = InsertDocumentCore($"{namePrefix}{index:D3}.md", AiKnowledgeDocumentStatus.Ready,
                AiKnowledgeVectorSyncStatus.Synced);
            document.Id = 2000 + index;
            return document;
        }).ToArray();
        await _fsql.Insert(documents).ExecuteAffrowsAsync();
    }

    private async Task<AiKnowledgeDocument> InsertDocumentAsync(string fileName, string status,
        string vectorSyncStatus)
    {
        var document = InsertDocumentCore(fileName, status, vectorSyncStatus);
        document.Id = ++_documentIdSeed;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private static AiKnowledgeDocument InsertDocumentCore(string fileName, string status, string vectorSyncStatus)
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, 900, fileName, "text/markdown", 10, OwnerId,
            $"T{Guid.NewGuid():N}");
        document.Status = status;
        document.VectorSyncStatus = vectorSyncStatus;
        return document;
    }

    private async Task<PageResult<AiKnowledgeDocumentVo>> HandleDocumentsAsync(PageQuery page,
        string? keyword = null, string? status = null, bool onlyFailed = false,
        IAiKnowledgeAccessGuard? guard = null, long knowledgeId = KnowledgeId,
        string? vectorSyncStatus = null)
    {
        var handler = new GetAiKnowledgeDocumentsQueryHandler(_fsql, Repository(knowledgeId),
            guard ?? AllowGuard(), Substitute.For<IAiKnowledgeOcrSnapshotStore>(),
            Substitute.For<IAiKnowledgeOcrPublishTaskStore>(),
            Substitute.For<IDocumentDownloadAccessReader>());
        return await handler.Handle(
            new GetAiKnowledgeDocumentsQuery(knowledgeId, page, keyword, status, vectorSyncStatus, onlyFailed),
            CancellationToken.None);
    }

    private async Task<AiKnowledgeWorkspaceVo?> HandleWorkspaceAsync(long knowledgeId = KnowledgeId,
        IAiKnowledgeAccessGuard? guard = null)
    {
        var modelCatalog = Substitute.For<IAiModelCatalog>();
        modelCatalog.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiModelCatalogItem>>(
            [
                new AiModelCatalogItem(1, "embedding", "测试向量模型", AiModelTypes.Embedding, true, true, 30, 1024)
            ]));
        var handler = new GetAiKnowledgeWorkspaceQueryHandler(_fsql, Repository(knowledgeId),
            guard ?? AllowGuard(), Substitute.For<IAiKnowledgeChunkPipelineStore>(), modelCatalog);
        return await handler.Handle(new GetAiKnowledgeWorkspaceQuery(knowledgeId), CancellationToken.None);
    }

    /// <summary>调用列表页 Handler 取同一数据集的三计数，用于核对摘要口径。</summary>
    private async Task<AiKnowledgeVo> HandleListAsync()
    {
        var page = await HandleListPageAsync();
        return page.Rows.Single(row => row.Id == KnowledgeId);
    }

    private async Task<PageResult<AiKnowledgeVo>> HandleListPageAsync(IReadOnlyList<long>? ids = null)
    {
        var modelCatalog = Substitute.For<IAiModelCatalog>();
        modelCatalog.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiModelCatalogItem>>(
            [
                new AiModelCatalogItem(1, "embedding", "测试向量模型", AiModelTypes.Embedding, true, true, 30, 1024)
            ]));
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>());
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetUserNamesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, string>>(new Dictionary<long, string>()));
        directory.GetUserDeptIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(null));
        directory.GetDeptNamesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, string>>(new Dictionary<long, string>()));

        var guard = AllowGuard();
        guard.ApplyVisibilityAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(_fsql.Select<AiKnowledgeBase>()));
        var handler = new GetAiKnowledgePageQueryHandler(guard,
            new AiKnowledgeVoAssembler(_fsql, modelCatalog, knowledgeStore, guard,
                Substitute.For<IAiKnowledgeChunkPipelineStore>(), directory,
                Options.Create(new AiRagOptions())));
        var page = await handler.Handle(
            new GetAiKnowledgePageQuery(new PageQuery(), null, null, null, ids),
            CancellationToken.None);
        return page;
    }

    private static IAiKnowledgeAccessGuard AllowGuard()
    {
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.CanAccessAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        guard.GetCapabilitiesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeCapabilities>
            {
                [KnowledgeId] = new(true, true, true, true)
            });
        return guard;
    }

    private Application.Ports.IAiKnowledgeStore Repository(long knowledgeId)
    {
        var store = Substitute.For<Application.Ports.IAiKnowledgeStore>();
        var knowledge = _fsql.Select<AiKnowledgeBase>().Where(a => a.Id == knowledgeId).First();
        store.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiKnowledgeBase?>(knowledge));
        return store;
    }
}
