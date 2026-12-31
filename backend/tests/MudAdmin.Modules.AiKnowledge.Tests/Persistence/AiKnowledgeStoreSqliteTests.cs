using FreeSql;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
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
namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeStoreSqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_knowledge_store_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeStore _store;
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    public AiKnowledgeStoreSqliteTests()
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
        _store = new AiKnowledgeStore(_fsql, new FixedTimeProvider(_now), queryScope, outboxWriter,
            Options.Create(new AiRagOptions()));
        _documentStore = new AiKnowledgeDocumentStore(_fsql, new FixedTimeProvider(_now), queryScope,
            outboxWriter, Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public void 知识库导入命令不得退出默认事务()
    {
        Assert.False(typeof(INonTransactionalCommand).IsAssignableFrom(typeof(ImportAiKnowledgeDocumentCommand)));
    }

    [Fact]
    public async Task 导出查询应只返回可见库内文档并支持编码检索()
    {
        var knowledge = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(knowledge.Id);
        var accessGuard = Substitute.For<IAiKnowledgeAccessGuard>();
        accessGuard.CanAccessAsync(knowledge.Id, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new GetAiKnowledgeDocumentExportQueryHandler(_fsql, _store, accessGuard);

        var rows = await handler.Handle(
            new GetAiKnowledgeDocumentExportQuery(knowledge.Id, Keyword: document.Code), default);

        var row = Assert.Single(rows);
        Assert.Equal(document.Code, row.Code);

        accessGuard.CanAccessAsync(knowledge.Id, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        Assert.Empty(await handler.Handle(new GetAiKnowledgeDocumentExportQuery(knowledge.Id), default));
    }

    [Fact]
    public async Task 更新应使用强版本条件并拒绝过期表单()
    {
        var row = await AddKnowledgeAsync();
        row.Name = "新名称";

        Assert.True(await _store.UpdateAsync(row, false, _now, default));
        row.MarkExpectedVersion(1);
        row.Name = "过期修改";
        Assert.False(await _store.UpdateAsync(row, false, _now.AddMinutes(1), default));

        var saved = await _store.GetAsync(row.Id);
        Assert.Equal("新名称", saved!.Name);
        Assert.Equal(2, saved.Version);
    }

    [Fact]
    public async Task 更换模型应重置全部文档并递增索引代次()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.Attempts = 2;
        document.IndexGeneration = 4;
        document.LeaseUntil = _now.AddMinutes(10);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                Status = document.Status,
                Attempts = document.Attempts,
                IndexGeneration = document.IndexGeneration,
                LeaseUntil = document.LeaseUntil
            }).Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        row.ChangeEmbeddingModel("new-embedding");
        Assert.True(await _store.UpdateAsync(row, true, _now, default));

        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, saved!.Status);
        Assert.Equal(5, saved.IndexGeneration);
        Assert.Equal(0, saved.Attempts);
        Assert.Null(saved.LeaseUntil);
    }

    [Fact]
    public async Task 仅本人数据范围应阻止越权读取和写入()
    {
        var visible = await AddKnowledgeAsync(ownerId: 1);
        var hidden = await AddKnowledgeAsync(ownerId: 2);
        var document = await AddDocumentAsync(hidden.Id);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var store = CreateStore(currentUser, guard);
        var documentStore = CreateDocumentStore(currentUser, guard);

        Assert.NotNull(await store.GetAsync(visible.Id));
        Assert.Null(await store.GetAsync(hidden.Id));
        Assert.False(await store.UpdateAsync(hidden, false, _now));
        Assert.False(await store.DeleteAsync(hidden));
        Assert.False(await documentStore.ReprocessAsync(hidden.Id, document.Id, AiKnowledgeOcrMode.Default, _now));
        Assert.False(await documentStore.DeleteDocumentAsync(hidden.Id, document.Id));
        Assert.NotNull(await _fsql.Select<AiKnowledgeBase>().Where(a => a.Id == hidden.Id).FirstAsync());
    }

    [Fact]
    public async Task 仅获授权用户应能读取并修改非本人知识库()
    {
        var hidden = await AddKnowledgeAsync(ownerId: 2);
        await _fsql.Insert(new ResourceGrant
        {
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = hidden.Id,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = 1,
            Actions = AiKnowledgeResourceAccess.EditBit
        }).ExecuteAffrowsAsync();
        var currentUser = new SelfUser(1);
        var store = CreateStore(currentUser, AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser));

        var loaded = await store.GetAsync(hidden.Id);
        Assert.NotNull(loaded);
        loaded!.Name = "授权修改";
        Assert.True(await store.UpdateAsync(loaded, false, _now.AddMinutes(1)));
        Assert.Equal("授权修改", (await store.GetAsync(hidden.Id))!.Name);
    }

    [Fact]
    public async Task 本人数据范围应过滤列表详情文档与原文下载()
    {
        var visible = await AddKnowledgeAsync(ownerId: 1);
        var hidden = await AddKnowledgeAsync(ownerId: 2);
        var visibleDocument = await AddDocumentAsync(visible.Id);
        var hiddenDocument = await AddDocumentAsync(hidden.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready })
            .Where(a => a.Id == visibleDocument.Id || a.Id == hiddenDocument.Id)
            .ExecuteAffrowsAsync();
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var store = CreateStore(currentUser, guard);
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding,
                false, true, 60, 2)]);
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>());
        knowledgeStore.ListPublishedKnowledgeIdsAsync(Arg.Any<CancellationToken>())
            .Returns([visible.Id, hidden.Id]);
        var files = Substitute.For<IStoredFileReader>();
        files.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent("原文"u8.ToArray(), "text/plain", "测试.txt"));

        var assembler = new AiKnowledgeVoAssembler(_fsql, models, knowledgeStore, guard,
            Substitute.For<IAiKnowledgeChunkPipelineStore>(),
            Substitute.For<ISystemDirectory>(), Options.Create(new AiRagOptions()));
        var page = await new GetAiKnowledgePageQueryHandler(guard, assembler)
            .Handle(new GetAiKnowledgePageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                null, null, null), default);
        var detail = await new GetAiKnowledgeQueryHandler(guard, assembler)
            .Handle(new GetAiKnowledgeQuery(hidden.Id), default);
        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, store,
                AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser),
                Substitute.For<IAiKnowledgeOcrSnapshotStore>(),
                Substitute.For<IAiKnowledgeOcrPublishTaskStore>(),
                Substitute.For<IDocumentDownloadAccessReader>())
            .Handle(new GetAiKnowledgeDocumentsQuery(hidden.Id, new PageQuery()), default);
        var reader = new AiKnowledgeContentReader(_fsql, store, knowledgeStore,
            AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser), files,
            Substitute.For<IDocumentDownloadAccessReader>());

        Assert.Equal(1, page.Total);
        Assert.Equal(visible.Id, Assert.Single(page.Rows).Id);
        Assert.Null(detail);
        Assert.Empty(documents.Rows);
        Assert.Equal(0, documents.Total);
        Assert.NotNull(await reader.GetForUserAsync(1, false, visible.Id, visibleDocument.Id));
        Assert.Null(await reader.GetForUserAsync(1, false, hidden.Id, hiddenDocument.Id));
        await files.DidNotReceive().ReadAsync(hiddenDocument.OssId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 导入文档原文下载应叠加源文档下载权限且能力位随之变化()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var direct = AiKnowledgeDocument.Create(knowledge.Id, 501, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        direct.Id = 5010;
        direct.Status = AiKnowledgeDocumentStatus.Ready;
        var imported = AiKnowledgeDocument.Create(knowledge.Id, 502, "导入.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", 902);
        imported.Id = 5020;
        imported.Status = AiKnowledgeDocumentStatus.Ready;
        await _fsql.Insert(new[] { direct, imported }).ExecuteAffrowsAsync();

        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var store = CreateStore(currentUser, guard);
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.ListPublishedKnowledgeIdsAsync(Arg.Any<CancellationToken>()).Returns([knowledge.Id]);
        var files = Substitute.For<IStoredFileReader>();
        files.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent("原文"u8.ToArray(), "text/plain", "测试.txt"));
        var downloadAccess = Substitute.For<IDocumentDownloadAccessReader>();
        downloadAccess.GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<long>());
        var reader = new AiKnowledgeContentReader(_fsql, store, knowledgeStore, guard, files, downloadAccess);

        // 直传文档不受源文档权限影响，且不调用端口。
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, direct.Id));
        await downloadAccess.DidNotReceive().GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());

        // 导入文档：源文档无下载权 → 拒绝，且不读取对象存储。
        Assert.Null(await reader.GetForUserAsync(1, false, knowledge.Id, imported.Id));
        await files.DidNotReceive().ReadAsync(502, Arg.Any<CancellationToken>());

        // 列表能力位与同一判定一致。
        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, store, guard,
                Substitute.For<IAiKnowledgeOcrSnapshotStore>(), Substitute.For<IAiKnowledgeOcrPublishTaskStore>(),
                downloadAccess)
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        var importedVo = Assert.Single(documents.Rows, row => row.Id == imported.Id);
        Assert.Equal(902, importedVo.SourceDocumentId);
        Assert.False(importedVo.CanDownloadOriginal);
        Assert.True(Assert.Single(documents.Rows, row => row.Id == direct.Id).CanDownloadOriginal);

        // 源文档授予下载权后恢复。
        downloadAccess.GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<long> { 902 });
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, imported.Id));
        var granted = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, store, guard,
                Substitute.For<IAiKnowledgeOcrSnapshotStore>(), Substitute.For<IAiKnowledgeOcrPublishTaskStore>(),
                downloadAccess)
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        Assert.True(Assert.Single(granted.Rows, row => row.Id == imported.Id).CanDownloadOriginal);
    }

    [Fact]
    public async Task 治理端下载未引用知识库文档成功而业务端受已发布引用约束()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var store = CreateStore(currentUser, guard);
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        // 模拟"未被任何已发布智能体引用"：已发布集合为空。
        knowledgeStore.ListPublishedKnowledgeIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<long>());
        var files = Substitute.For<IStoredFileReader>();
        files.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent("原文"u8.ToArray(), "text/plain", "测试.txt"));
        var reader = new AiKnowledgeContentReader(_fsql, store, knowledgeStore, guard, files,
            Substitute.For<IDocumentDownloadAccessReader>());

        // 治理端（requirePublishedReference=false）跳过已发布约束 → 成功（修复）。
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, document.Id));
        // 业务端（requirePublishedReference=true）但未被引用 → 拒绝。
        Assert.Null(await reader.GetForUserAsync(1, true, knowledge.Id, document.Id));
    }

    [Fact]
    public async Task 授权保存推进资源版本使基于旧版本的第二次保存冲突()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var store = CreateStore(currentUser, guard);
        var handler = new SaveAiKnowledgeGrantsCommandHandler(store, guard,
            Substitute.For<IResourceGrantService>(), new FixedTimeProvider(_now));

        await handler.Handle(new SaveAiKnowledgeGrantsCommand(knowledge.Id,
            new SaveResourceGrantsBo { Version = 1 }), default);
        var after = await store.GetAsync(knowledge.Id);
        Assert.NotNull(after);
        Assert.Equal(2, after!.Version);

        // 仍用旧版本 1 再次保存 → 并发冲突（修复）。
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(new SaveAiKnowledgeGrantsCommand(knowledge.Id,
                new SaveResourceGrantsBo { Version = 1 }), default).AsTask());
    }

    [Fact]
    public async Task 修改重排模型应持久化但不重建索引()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready, IndexGeneration = 3 })
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        await CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = row.Id,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding",
            RerankModelKey = "rerank"
        }), default);

        var saved = await _store.GetAsync(row.Id);
        Assert.Equal("rerank", saved!.RerankModelKey);
        // 重排是查询期策略：分段与索引代次保持不变。
        var savedDocument = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, savedDocument!.Status);
        Assert.Equal(3, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 重排模型不存在或类型不符应拒绝更新且不改动数据()
    {
        var row = await AddKnowledgeAsync();
        var handler = CreateUpdateHandler();

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                RerankModelKey = "missing"
            }), default));
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                RerankModelKey = "embedding"
            }), default));

        var saved = await _store.GetAsync(row.Id);
        Assert.Null(saved!.RerankModelKey);
        Assert.Equal(1, saved.Version);
    }

    [Fact]
    public async Task 修改分块数值覆盖应持久化并触发整库重建索引()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready, IndexGeneration = 3 })
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        await CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = row.Id,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding",
            ChunkTargetChars = 800,
            ChunkOverlapChars = 100
        }), default);

        var saved = await _store.GetAsync(row.Id);
        Assert.Equal(800, saved!.ChunkTargetChars);
        Assert.Equal(100, saved.ChunkOverlapChars);
        var savedDocument = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, savedDocument!.Status);
        Assert.Equal(4, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 修改检索融合口径应持久化但不重建索引()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready, IndexGeneration = 3 })
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        await CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = row.Id,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding",
            VectorSimilarityWeight = 0.6,
            VectorOnly = false,
            RankFeatureEnabled = true
        }), default);

        var saved = await _store.GetAsync(row.Id);
        Assert.Equal(0.6, saved!.VectorSimilarityWeight);
        Assert.False(saved.VectorOnly);
        Assert.True(saved.RankFeatureEnabled);
        var savedDocument = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, savedDocument!.Status);
        Assert.Equal(3, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 分块预设与父子开关等库级覆盖应持久化()
    {
        var row = await AddKnowledgeAsync();

        await CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = row.Id,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding",
            ChunkingPreset = "qa",
            ChunkOverlapPercent = 10,
            AutoQuestions = true,
            ParentChild = true,
            DefaultOcrMode = "Basic",
            VisualModelKey = "vl"
        }), default);

        var saved = await _store.GetAsync(row.Id);
        Assert.Equal("qa", saved!.ChunkingPreset);
        Assert.Equal(10, saved.ChunkOverlapPercent);
        Assert.True(saved.AutoQuestions);
        Assert.True(saved.ParentChild);
        Assert.Equal("Basic", saved.DefaultOcrMode);
        Assert.Equal("vl", saved.VisualModelKey);
    }

    [Fact]
    public async Task 分块数值未变化时不应重建索引()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Ready, IndexGeneration = 3 })
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        await CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = row.Id,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding"
        }), default);

        var savedDocument = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, savedDocument!.Status);
        Assert.Equal(3, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 非法分块数值组合应被拒绝且不改动数据()
    {
        var row = await AddKnowledgeAsync();

        await Assert.ThrowsAsync<DomainException>(() =>
            CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                ChunkTargetChars = 200,
                ChunkOverlapChars = 200
            }), default).AsTask());

        var saved = await _store.GetAsync(row.Id);
        Assert.Null(saved!.ChunkTargetChars);
        Assert.Null(saved.ChunkOverlapChars);
        Assert.Equal(1, saved.Version);
    }

    private AiKnowledgeStore CreateStore(ICurrentUser? currentUser = null,
        IAiKnowledgeAccessGuard? accessGuard = null)
        => new(_fsql, new FixedTimeProvider(_now),
            new AiKnowledgeQueryScope(currentUser ?? Substitute.For<ICurrentUser>(),
                accessGuard ?? Substitute.For<IAiKnowledgeAccessGuard>()),
            new AiKnowledgeVectorOutboxWriter(_fsql), Options.Create(new AiRagOptions()));

    private AiKnowledgeDocumentStore CreateDocumentStore(ICurrentUser? currentUser = null,
        IAiKnowledgeAccessGuard? accessGuard = null)
        => new(_fsql, new FixedTimeProvider(_now),
            new AiKnowledgeQueryScope(currentUser ?? Substitute.For<ICurrentUser>(),
                accessGuard ?? Substitute.For<IAiKnowledgeAccessGuard>()),
            new AiKnowledgeVectorOutboxWriter(_fsql),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));

    private UpdateAiKnowledgeCommandHandler CreateUpdateHandler()
    {
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        models.FindAsync("rerank", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(2, "rerank", "重排模型", AiModelTypes.Rerank, false, true, 60, 0));
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>());
        return new UpdateAiKnowledgeCommandHandler(_store, models, knowledgeStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), new FixedTimeProvider(_now),
            Options.Create(new AiRagOptions()));
    }

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(long ownerId = 1)
    {
        var row = AiKnowledgeBase.Create("测试知识库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
        row.Id = 100 + Random.Shared.Next(10000);
        row.CreateDept = 100;
        await _store.AddAsync(row);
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
