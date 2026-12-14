using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using NSubstitute;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeRepositorySqliteTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_knowledge_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeRepository _repository;
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    public AiKnowledgeRepositorySqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorOutbox>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorDelete>();
            fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        // 与生产（FreeSqlConfigurator）一致：注册 del_flag 逻辑删除全局过滤器，软删语义依赖它。
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            Substitute.For<ICurrentUser>(), Substitute.For<IAiKnowledgeAccessGuard>(),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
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
        await _fsql.Update<AiKnowledgeRow>().Set(a => a.Status, AiKnowledgeStatus.Disabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(900, Arg.Any<CancellationToken>()).Returns(true);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            Substitute.For<ICurrentUser>(), Substitute.For<IAiKnowledgeAccessGuard>(), guard,
            Options.Create(new AiRagOptions()), NullLogger<AiKnowledgeRepository>.Instance);
        var request = new DocumentImportToKnowledgeRequestedEvent(900, 1900, "文档.txt", "text/plain", 10,
            [enabled.Id, disabled.Id, enabled.Id], 1);

        Assert.Equal(1, await repository.ImportDocumentAsync(request, TestCodeAsync, _now));
        Assert.Equal(0, await repository.ImportDocumentAsync(request, TestCodeAsync, _now));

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
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            Substitute.For<ICurrentUser>(), Substitute.For<IAiKnowledgeAccessGuard>(), guard,
            Options.Create(new AiRagOptions()), NullLogger<AiKnowledgeRepository>.Instance);
        var request = new DocumentImportToKnowledgeRequestedEvent(901, 1901, "文档.txt", "text/plain", 10,
            [knowledge.Id], 1);

        Assert.Equal(0, await repository.ImportDocumentAsync(request, TestCodeAsync, _now));
        Assert.Equal(0, await _fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.SourceDocumentId == 901).CountAsync());
    }

    [Fact]
    public void 知识库导入命令必须进入事务管道()
    {
        Assert.True(typeof(ITransactionalCommand).IsAssignableFrom(typeof(ImportAiKnowledgeDocumentCommand)));
    }

    [Fact]
    public async Task 导出查询应只返回可见库内文档并支持编码检索()
    {
        var knowledge = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(knowledge.Id);
        var accessGuard = Substitute.For<IAiKnowledgeAccessGuard>();
        accessGuard.CanAccessAsync(knowledge.Id, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new GetAiKnowledgeDocumentExportQueryHandler(_fsql, _repository, accessGuard);

        var rows = await handler.Handle(
            new GetAiKnowledgeDocumentExportQuery(knowledge.Id, Keyword: document.Code), default);

        var row = Assert.Single(rows);
        Assert.Equal(document.Code, row.Code);

        accessGuard.CanAccessAsync(knowledge.Id, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        Assert.Empty(await handler.Handle(new GetAiKnowledgeDocumentExportQuery(knowledge.Id), default));
    }

    [Fact]
    public async Task 待索引扫描只返回启用且未软删知识库的文档()
    {
        var enabled = await AddKnowledgeAsync();
        var disabled = await AddKnowledgeAsync();
        var deleted = await AddKnowledgeAsync();
        await _fsql.Update<AiKnowledgeRow>().Set(a => a.Status, AiKnowledgeStatus.Disabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeRow>().Set(a => a.DelFlag, "1")
            .Where(a => a.Id == deleted.Id).ExecuteAffrowsAsync();
        var enabledDocument = await AddDocumentAsync(enabled.Id);
        var disabledDocument = await AddDocumentAsync(disabled.Id);
        var deletedDocument = await AddDocumentAsync(deleted.Id);

        var scanned = await _repository.GetPendingDocumentIdsAsync(100, _now);

        Assert.Contains(enabledDocument.Id, scanned);
        Assert.DoesNotContain(disabledDocument.Id, scanned);
        Assert.DoesNotContain(deletedDocument.Id, scanned);

        // 重新启用后无需人工重试：停用期间保留的 Pending 行自动回到扫描结果。
        await _fsql.Update<AiKnowledgeRow>().Set(a => a.Status, AiKnowledgeStatus.Enabled)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();
        Assert.Contains(disabledDocument.Id, await _repository.GetPendingDocumentIdsAsync(100, _now));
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
        await _repository.AddDocumentAsync(leased);
        var expiredProcessing = AiKnowledgeDocument.Create(knowledge.Id, 1998, "已过期.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        expiredProcessing.Id = 1998;
        expiredProcessing.Status = AiKnowledgeDocumentStatus.Processing;
        expiredProcessing.LeaseUntil = _now.AddMinutes(-5);
        await _repository.AddDocumentAsync(expiredProcessing);

        var scanned = await _repository.GetPendingDocumentIdsAsync(100, _now);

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
        await _repository.AddDocumentAsync(first);
        await _repository.AddDocumentAsync(second);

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
        await _repository.AddDocumentAsync(direct);
        await ImportAsync(knowledge.Id, 910, 7900);

        var ossIds = await _repository.ListDirectDocumentOssIdsAsync(knowledge.Id);

        Assert.Equal([7003L], ossIds);
    }

    [Fact]
    public async Task 导入状态与引用查询不应把直传文档当成文档中心文件()
    {
        var knowledge = await AddKnowledgeAsync();
        var direct = AiKnowledgeDocument.Create(knowledge.Id, 7004, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        direct.Id = 9004;
        await _repository.AddDocumentAsync(direct);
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

    private async Task ImportAsync(long knowledgeId, long sourceDocumentId, long ossId)
    {
        var guard = Substitute.For<IDocumentKnowledgeImportGuard>();
        guard.LockAvailableAsync(sourceDocumentId, Arg.Any<CancellationToken>()).Returns(true);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            Substitute.For<ICurrentUser>(), Substitute.For<IAiKnowledgeAccessGuard>(), guard,
            Options.Create(new AiRagOptions()), NullLogger<AiKnowledgeRepository>.Instance);
        var request = new DocumentImportToKnowledgeRequestedEvent(sourceDocumentId, ossId, "导入.txt", "text/plain", 10,
            [knowledgeId], 1);

        Assert.Equal(1, await repository.ImportDocumentAsync(request, TestCodeAsync, _now));
    }

    [Fact]
    public async Task 更新应使用强版本条件并拒绝过期表单()
    {
        var row = await AddKnowledgeAsync();
        row.Name = "新名称";

        Assert.True(await _repository.UpdateAsync(row, false, _now, default));
        row.MarkExpectedVersion(1);
        row.Name = "过期修改";
        Assert.False(await _repository.UpdateAsync(row, false, _now.AddMinutes(1), default));

        var saved = await _repository.GetAsync(row.Id);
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
        Assert.True(await _repository.UpdateAsync(row, true, _now, default));

        var saved = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, saved!.Status);
        Assert.Equal(5, saved.IndexGeneration);
        Assert.Equal(0, saved.Attempts);
        Assert.Null(saved.LeaseUntil);
    }

    [Fact]
    public async Task 租约应阻止重复抢占并允许过期文档重抢()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var first = await _repository.ClaimAsync(document.Id, _now, 10, 3, default);
        Assert.NotNull(first);
        Assert.Null(await _repository.ClaimAsync(document.Id, _now.AddMinutes(1), 10, 3, default));

        var reclaimed = await _repository.ClaimAsync(document.Id, _now.AddMinutes(11), 10, 3, default);
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed.Attempts);
        Assert.Equal(_now.AddMinutes(21), reclaimed.LeaseUntil);
    }

    [Fact]
    public async Task 亚毫秒租约应使用数据库读回精度并支持完成与失败()
    {
        var now = _now.AddTicks(1_234_567);
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _repository.ClaimAsync(document.Id, now, 10, 3, default);
        var saved = await _repository.GetDocumentAsync(document.Id);

        Assert.NotNull(lease);
        Assert.Equal(saved!.LeaseUntil, lease.LeaseUntil);
        var chunks = new[]
        {
            new AiKnowledgeIndexChunk(1, "第一段", 3, new ReadOnlyMemory<float>(new float[] { 1, 0, 0 }))
        };
        var target = new AiVectorTargetSnapshot(900, row.Id, document.Id, lease.Generation, lease.Attempts,
            AiVectorStoreOptions.BuiltIn, "collection", 3, "embedding");
        Assert.True(await new CompleteAiKnowledgeDocumentCommandHandler(_repository,
            new FixedTimeProvider(now)).Handle(new CompleteAiKnowledgeDocumentCommand(lease, chunks, target), default));
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, (await _repository.GetDocumentAsync(document.Id))!.Status);

        var failedRow = await AddKnowledgeAsync();
        var failedDocument = await AddDocumentAsync(failedRow.Id);
        var failedLease = await _repository.ClaimAsync(failedDocument.Id, now, 10, 3, default);
        Assert.True(await new FailAiKnowledgeDocumentCommandHandler(_repository)
            .Handle(new FailAiKnowledgeDocumentCommand(failedLease!, "测试失败"), default));
        var failed = await _repository.GetDocumentAsync(failedDocument.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Failed, failed!.Status);
        Assert.Equal("测试失败", failed.LastError);
        Assert.Null(failed.LeaseUntil);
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
    public async Task 完成索引应原子替换分段并拒绝失效租约()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _repository.ClaimAsync(document.Id, _now, 10, 3, default);
        var current = await _repository.GetDocumentAsync(document.Id);
        var vector = MemoryMarshal.AsBytes(new float[] { 1, 0, 0 }.AsSpan()).ToArray();
        var chunks = new[] { AiKnowledgeChunk.Create(document.Id, row.Id, 1, "第一段", 3, vector) };
        chunks[0].Id = row.Id + 3000;

        await _repository.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(900,
            row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
            "collection", 3, "embedding"), _now.AddSeconds(1), default);
        var saved = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, saved!.Status);
        Assert.Equal(1, saved.ChunkCount);
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().ToListAsync());

        await Assert.ThrowsAnyAsync<MudAdmin.SharedKernel.Exceptions.DomainException>(
            () => _repository.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(901,
                row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
                "collection", 3, "embedding"), _now.AddSeconds(2), default));
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().ToListAsync());
        Assert.NotNull(lease);
    }

    [Fact]
    public async Task 仅本人数据范围应阻止越权读取和写入()
    {
        var visible = await AddKnowledgeAsync(ownerId: 1);
        var hidden = await AddKnowledgeAsync(ownerId: 2);
        var document = await AddDocumentAsync(hidden.Id);
        var currentUser = new SelfUser(1);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            currentUser, AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);

        Assert.NotNull(await repository.GetAsync(visible.Id));
        Assert.Null(await repository.GetAsync(hidden.Id));
        Assert.False(await repository.UpdateAsync(hidden, false, _now));
        Assert.False(await repository.DeleteAsync(hidden));
        Assert.False(await repository.ReprocessAsync(hidden.Id, document.Id, AiKnowledgeOcrMode.Default, _now));
        Assert.False(await repository.DeleteDocumentAsync(hidden.Id, document.Id));
        Assert.NotNull(await _fsql.Select<AiKnowledgeRow>().Where(a => a.Id == hidden.Id).FirstAsync());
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
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now),
            currentUser, AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);

        var loaded = await repository.GetAsync(hidden.Id);
        Assert.NotNull(loaded);
        loaded!.Name = "授权修改";
        Assert.True(await repository.UpdateAsync(loaded, false, _now.AddMinutes(1)));
        Assert.Equal("授权修改", (await repository.GetAsync(hidden.Id))!.Name);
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
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser,
            AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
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

        var page = await new GetAiKnowledgePageQueryHandler(_fsql, models, knowledgeStore,
                AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser), Substitute.For<ISystemDirectory>())
            .Handle(new GetAiKnowledgePageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                null, null, null), default);
        var detail = await new GetAiKnowledgeQueryHandler(_fsql, models, knowledgeStore,
                AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser), Substitute.For<ISystemDirectory>())
            .Handle(new GetAiKnowledgeQuery(hidden.Id), default);
        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, repository,
                AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser),
                Substitute.For<IDocumentDownloadAccessReader>())
            .Handle(new GetAiKnowledgeDocumentsQuery(hidden.Id, new PageQuery()), default);
        var reader = new AiKnowledgeContentReader(_fsql, repository, knowledgeStore,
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
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.ListPublishedKnowledgeIdsAsync(Arg.Any<CancellationToken>()).Returns([knowledge.Id]);
        var files = Substitute.For<IStoredFileReader>();
        files.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent("原文"u8.ToArray(), "text/plain", "测试.txt"));
        var downloadAccess = Substitute.For<IDocumentDownloadAccessReader>();
        downloadAccess.GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<long>());
        var reader = new AiKnowledgeContentReader(_fsql, repository, knowledgeStore, guard, files, downloadAccess);

        // 直传文档不受源文档权限影响，且不调用端口。
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, direct.Id));
        await downloadAccess.DidNotReceive().GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());

        // 导入文档：源文档无下载权 → 拒绝，且不读取对象存储。
        Assert.Null(await reader.GetForUserAsync(1, false, knowledge.Id, imported.Id));
        await files.DidNotReceive().ReadAsync(502, Arg.Any<CancellationToken>());

        // 列表能力位与同一判定一致。
        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, repository, guard, downloadAccess)
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        var importedVo = Assert.Single(documents.Rows, row => row.Id == imported.Id);
        Assert.Equal(902, importedVo.SourceDocumentId);
        Assert.False(importedVo.CanDownloadOriginal);
        Assert.True(Assert.Single(documents.Rows, row => row.Id == direct.Id).CanDownloadOriginal);

        // 源文档授予下载权后恢复。
        downloadAccess.GetDownloadableIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<long> { 902 });
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, imported.Id));
        var granted = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, repository, guard, downloadAccess)
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        Assert.True(Assert.Single(granted.Rows, row => row.Id == imported.Id).CanDownloadOriginal);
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

        Assert.Null(await _repository.ClaimAsync(document.Id, _now, 10, 3));
        var saved = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Failed, saved!.Status);
        Assert.Equal(3, saved.Attempts);
        Assert.Null(saved.LeaseUntil);
        Assert.Contains("最大重试次数", saved.LastError);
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

        var saved = await _repository.GetAsync(row.Id);
        Assert.Equal("rerank", saved!.RerankModelKey);
        // 重排是查询期策略：分段与索引代次保持不变。
        var savedDocument = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, savedDocument!.Status);
        Assert.Equal(3, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 重排模型不存在或类型不符应拒绝更新且不改动数据()
    {
        var row = await AddKnowledgeAsync();
        var handler = CreateUpdateHandler();

        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(async () =>
            await handler.Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                RerankModelKey = "missing"
            }), default));
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(async () =>
            await handler.Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                RerankModelKey = "embedding"
            }), default));

        var saved = await _repository.GetAsync(row.Id);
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

        var saved = await _repository.GetAsync(row.Id);
        Assert.Equal(800, saved!.ChunkTargetChars);
        Assert.Equal(100, saved.ChunkOverlapChars);
        var savedDocument = await _repository.GetDocumentAsync(document.Id);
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

        var saved = await _repository.GetAsync(row.Id);
        Assert.Equal(0.6, saved!.VectorSimilarityWeight);
        Assert.False(saved.VectorOnly);
        Assert.True(saved.RankFeatureEnabled);
        var savedDocument = await _repository.GetDocumentAsync(document.Id);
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

        var saved = await _repository.GetAsync(row.Id);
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

        var savedDocument = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, savedDocument!.Status);
        Assert.Equal(3, savedDocument.IndexGeneration);
    }

    [Fact]
    public async Task 非法分块数值组合应被拒绝且不改动数据()
    {
        var row = await AddKnowledgeAsync();

        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.DomainException>(() =>
            CreateUpdateHandler().Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = row.Id,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                ChunkTargetChars = 200,
                ChunkOverlapChars = 200
            }), default).AsTask());

        var saved = await _repository.GetAsync(row.Id);
        Assert.Null(saved!.ChunkTargetChars);
        Assert.Null(saved.ChunkOverlapChars);
        Assert.Equal(1, saved.Version);
    }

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
        return new UpdateAiKnowledgeCommandHandler(_repository, models, knowledgeStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), new FixedTimeProvider(_now),
            Options.Create(new AiRagOptions()));
    }

    private async Task<AiKnowledgeRow> AddKnowledgeAsync(long ownerId = 1)
    {
        var row = AiKnowledgeRow.Create("测试知识库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
        row.Id = 100 + Random.Shared.Next(10000);
        row.CreateDept = 100;
        await _repository.AddAsync(row);
        return row;
    }

    private static Task<string> TestCodeAsync(CancellationToken _)
        => Task.FromResult($"T{Guid.NewGuid():N}");

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long knowledgeId)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, knowledgeId + 1000, "测试.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = knowledgeId + 2000;
        await _repository.AddDocumentAsync(document);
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

    [Fact]
    public async Task 治理端下载未引用知识库文档成功而业务端受已发布引用约束()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();

        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        // 模拟"未被任何已发布智能体引用"：已发布集合为空。
        knowledgeStore.ListPublishedKnowledgeIdsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<long>());
        var files = Substitute.For<IStoredFileReader>();
        files.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent("原文"u8.ToArray(), "text/plain", "测试.txt"));
        var reader = new AiKnowledgeContentReader(_fsql, repository, knowledgeStore, guard, files,
            Substitute.For<IDocumentDownloadAccessReader>());

        // 治理端（requirePublishedReference=false）跳过已发布约束 → 成功（修复 FIX-01）。
        Assert.NotNull(await reader.GetForUserAsync(1, false, knowledge.Id, document.Id));
        // 业务端（requirePublishedReference=true）但未被引用 → 拒绝。
        Assert.Null(await reader.GetForUserAsync(1, true, knowledge.Id, document.Id));
    }

    [Fact]
    public async Task 删除文档应为逻辑删除且列表与详情不再返回该文档()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);

        Assert.True(await repository.DeleteDocumentAsync(knowledge.Id, document.Id));

        // 行保留（逻辑删除）：del_flag='1'，但普通查询因全局过滤器读不到。
        var raw = await _fsql.Select<AiKnowledgeDocument>().DisableGlobalFilter()
            .Where(a => a.Id == document.Id).FirstAsync();
        Assert.NotNull(raw);
        Assert.Equal("1", raw!.DelFlag);
        Assert.Null(await repository.GetDocumentAsync(document.Id));

        var documents = await new GetAiKnowledgeDocumentsQueryHandler(_fsql, repository, guard,
                Substitute.For<IDocumentDownloadAccessReader>())
            .Handle(new GetAiKnowledgeDocumentsQuery(knowledge.Id, new PageQuery()), default);
        Assert.DoesNotContain(documents.Rows, row => row.Id == document.Id);
    }

    [Fact]
    public async Task 授权保存推进资源版本使基于旧版本的第二次保存冲突()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
        var handler = new SaveAiKnowledgeGrantsCommandHandler(repository, guard,
            Substitute.For<IResourceGrantService>(), new FixedTimeProvider(_now));

        await handler.Handle(new SaveAiKnowledgeGrantsCommand(knowledge.Id,
            new SaveResourceGrantsBo { Version = 1 }), default);
        var after = await repository.GetAsync(knowledge.Id);
        Assert.NotNull(after);
        Assert.Equal(2, after!.Version);

        // 仍用旧版本 1 再次保存 → 并发冲突（修复 FIX-04）。
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ConcurrencyConflictException>(() =>
            handler.Handle(new SaveAiKnowledgeGrantsCommand(knowledge.Id,
                new SaveResourceGrantsBo { Version = 1 }), default).AsTask());
    }

    [Fact]
    public async Task 索引进度上报只改阶段与百分比且过期租约无效()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var lease = await _repository.ClaimAsync(document.Id, _now, 5, 3);
        Assert.NotNull(lease);
        var claimed = await _repository.GetDocumentAsync(document.Id);
        var version = claimed!.Version;

        await _repository.ReportIndexProgressAsync(document.Id, lease!.Generation, lease.LeaseUntil,
            AiKnowledgeIndexProgress.StageEmbedding, 42);

        var reported = await _repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeIndexProgress.StageEmbedding, reported!.IndexStage);
        Assert.Equal(42, reported.IndexProgress);
        // 进度只是心跳：不能推进资源版本，否则会与完成命令的版本 CAS 互相踩踏。
        Assert.Equal(version, reported.Version);

        // 租约已变化的旧任务写入必须无效（fencing）。
        await _repository.ReportIndexProgressAsync(document.Id, lease.Generation,
            lease.LeaseUntil.AddMinutes(1), AiKnowledgeIndexProgress.StageEmbedding, 90);
        Assert.Equal(42, (await _repository.GetDocumentAsync(document.Id))!.IndexProgress);
    }

    [Fact]
    public async Task 处理中取消只打标志且索引器收口后释放租约并退出扫描()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
        var lease = await repository.ClaimAsync(document.Id, _now, 5, 3);
        Assert.NotNull(lease);

        Assert.True(await repository.RequestCancelAsync(knowledge.Id, document.Id, _now));
        var flagOnly = await repository.GetDocumentAsync(document.Id);
        // 处理中不能立即改写终态：进行中的完成命令会把状态覆盖回来，只能先打标。
        Assert.Equal(AiKnowledgeDocumentStatus.Processing, flagOnly!.Status);
        Assert.True(flagOnly.CancelRequested);
        // 重复请求幂等。
        Assert.True(await repository.RequestCancelAsync(knowledge.Id, document.Id, _now));

        Assert.True(await repository.IsCancelRequestedAsync(document.Id, lease!.Generation));
        Assert.True(await repository.CancelIndexAsync(lease, _now));

        var cancelled = await repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, cancelled!.Status);
        Assert.Null(cancelled.LeaseUntil);
        Assert.False(cancelled.CancelRequested);
        Assert.Equal(AiKnowledgeIndexProgress.StageIdle, cancelled.IndexStage);
        // 已取消是终态：不进入自动扫描，需显式重新索引才会回到 Pending。
        Assert.DoesNotContain(document.Id, await repository.GetPendingDocumentIdsAsync(100, _now));

        // 过期租约不能再收口（已释放后 CAS 失效）。
        Assert.False(await repository.CancelIndexAsync(lease, _now));
    }

    [Fact]
    public async Task 待处理取消直接转终态且重新索引回到待处理()
    {
        var knowledge = await AddKnowledgeAsync(ownerId: 1);
        var document = await AddDocumentAsync(knowledge.Id);
        var currentUser = new SelfUser(1);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, new FixedTimeProvider(_now), currentUser, guard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);

        Assert.True(await repository.RequestCancelAsync(knowledge.Id, document.Id, _now));
        var cancelled = await repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Cancelled, cancelled!.Status);

        Assert.True(await repository.ReprocessAsync(knowledge.Id, document.Id, AiKnowledgeOcrMode.Default, _now));
        var requeued = await repository.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, requeued!.Status);
        Assert.False(requeued.CancelRequested);
    }

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
