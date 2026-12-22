using System.Runtime.InteropServices;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeIndexPublicationStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_index_publication_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeIndexLeaseStore _leaseStore;
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeIndexPublicationStore _publicationStore;
    private readonly DateTime _now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    public AiKnowledgeIndexPublicationStoreTests()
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
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        _leaseStore = new AiKnowledgeIndexLeaseStore(_fsql, new FixedTimeProvider(_now), queryScope, outboxWriter,
            NullLogger<AiKnowledgeIndexLeaseStore>.Instance);
        _documentStore = new AiKnowledgeDocumentStore(_fsql, new FixedTimeProvider(_now), queryScope,
            outboxWriter, Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
        _publicationStore = new AiKnowledgeIndexPublicationStore(_fsql, outboxWriter,
            Options.Create(new AiRagOptions()));
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 完成索引应原子替换分段并拒绝失效租约()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 10, 3, default);
        var current = await _documentStore.GetDocumentAsync(document.Id);
        var vector = MemoryMarshal.AsBytes(new float[] { 1, 0, 0 }.AsSpan()).ToArray();
        var chunks = new[] { AiKnowledgeChunk.Create(document.Id, row.Id, 1, "第一段", 3, vector) };
        chunks[0].Id = row.Id + 3000;

        await _publicationStore.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(900,
            row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
            "collection", 3, "embedding"), lease!.RunId, _now.AddSeconds(1), default);
        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, saved!.Status);
        Assert.Equal(1, saved.ChunkCount);
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().ToListAsync());

        await Assert.ThrowsAnyAsync<DomainException>(
            () => _publicationStore.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(901,
                row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
                "collection", 3, "embedding"), "stale-run", _now.AddSeconds(2), default));
        Assert.Single(await _fsql.Select<AiKnowledgeChunk>().ToListAsync());
        Assert.NotNull(lease);
    }

    [Fact]
    public async Task 完成发布应拒绝已被取代的运行标识()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 10, 3, default);
        Assert.NotNull(lease);
        var current = await _documentStore.GetDocumentAsync(document.Id);
        // 模拟抢占者已接管：库内运行标识易主，旧尝试仍持有内存中的 Processing 快照。
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.LastRunId, "newer-run")
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        var vector = MemoryMarshal.AsBytes(new float[] { 1, 0, 0 }.AsSpan()).ToArray();
        var chunks = new[] { AiKnowledgeChunk.Create(document.Id, row.Id, 1, "第一段", 3, vector) };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => _publicationStore.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(950,
                row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
                "collection", 3, "embedding"), lease!.RunId, _now.AddSeconds(1)));

        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeDocumentStatus.Processing, saved!.Status);
        Assert.Equal(0, saved.ChunkCount);
        Assert.Null(saved.PublishedTargetId);
    }

    [Fact]
    public async Task 完成索引应把实际生效解析档位与摘要代次一同落库()
    {
        var row = await AddKnowledgeAsync();
        var document = await AddDocumentAsync(row.Id);
        document.ParseProfile = AiKnowledgeParseProfile.MinerU;
        await _fsql.Update<AiKnowledgeDocument>().Set(a => a.ParseProfile, AiKnowledgeParseProfile.MinerU)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        var lease = await _leaseStore.ClaimAsync(document.Id, _now, 10, 3, default);
        var current = await _documentStore.GetDocumentAsync(document.Id);
        var vector = MemoryMarshal.AsBytes(new float[] { 1, 0, 0 }.AsSpan()).ToArray();
        var chunks = new[] { AiKnowledgeChunk.Create(document.Id, row.Id, 1, "第一段", 3, vector) };
        chunks[0].Id = row.Id + 4000;

        await _publicationStore.ReplaceChunksAsync(current!, chunks, new AiVectorTargetSnapshot(960,
            row.Id, document.Id, current!.IndexGeneration, current.Attempts, AiVectorStoreOptions.BuiltIn,
            "collection", 3, "embedding"), lease!.RunId, _now.AddSeconds(1), default);

        var saved = await _documentStore.GetDocumentAsync(document.Id);
        Assert.Equal(AiKnowledgeParseProfile.MinerU, saved!.ParseProfile);
    }

    private async Task<AiKnowledgeRow> AddKnowledgeAsync(long ownerId = 1)
    {
        var row = AiKnowledgeRow.Create("测试知识库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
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

    private sealed class FixedTimeProvider(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
