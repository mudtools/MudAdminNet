using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiKnowledgeKeywordSearchSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long TargetId = 400;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_keyword_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeKeywordSearchSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        new AiKnowledgeSearchIndexInitializer(_fsql, Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeSearchIndexInitializer>.Instance).EnsureAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task Sqlite全文索引应命中中文短语并排除无关分段()
    {
        await SeedReadyDocumentAsync();
        var repository = Repository();

        var rows = await repository.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([300L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task Sqlite全文索引应支持英文与数字查询()
    {
        await SeedReadyDocumentAsync();
        var repository = Repository();

        var rows = await repository.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("MudAdmin 2026"), 10, "MudAdmin 2026");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 隐藏父行不应进入关键词召回()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.IsVisible, false)
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var fullText = await Repository().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");
        var like = await Repository(new AiRagOptions { HybridSearchMode = AiRagOptions.HybridSearchModeLike })
            .ListKeywordChunksAsync([KnowledgeId],
                AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(fullText);
        Assert.Empty(like);
    }

    [Fact]
    public async Task 分段内容更新应通过触发器同步全文索引()
    {
        await SeedReadyDocumentAsync();
        var repository = Repository();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "完全无关的内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var rows = await repository.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(rows);
    }

    [Fact]
    public async Task 关键词字段应被全文索引命中()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();

        var rows = await Repository().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 问题字段应被LIKE回退命中()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Questions, "如何使用知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();
        await DropFullTextIndexAsync();

        var rows = await Repository().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Equal([301L], rows.Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 增强字段更新应通过触发器同步全文索引()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, "无关内容")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "知识库权限")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Keywords, "其他关键词")
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();

        var rows = await Repository().ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10, "知识库权限");

        Assert.Empty(rows);
    }

    [Fact]
    public async Task 关闭全文模式或索引缺失时应回退LIKE()
    {
        await SeedReadyDocumentAsync();
        await DropFullTextIndexAsync();
        var tokens = AiKnowledgeKeywordSearch.Tokenize("知识库权限");

        var likeRepository = Repository(new AiRagOptions
        {
            HybridSearchMode = AiRagOptions.HybridSearchModeLike
        });
        var autoRepository = Repository();

        Assert.Equal([300L],
            (await likeRepository.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限"))
            .Select(a => a.ChunkId));
        Assert.Equal([300L],
            (await autoRepository.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限"))
            .Select(a => a.ChunkId));
    }

    [Fact]
    public async Task 短查询应回退LIKE且不依赖全文索引()
    {
        await SeedReadyDocumentAsync();
        await DropFullTextIndexAsync();
        var repository = Repository();

        var rows = await repository.ListKeywordChunksAsync([KnowledgeId],
            AiKnowledgeKeywordSearch.Tokenize("权限"), 10, "权限");

        Assert.Equal([300L], rows.Select(a => a.ChunkId));
    }

    private AiKnowledgeRepository Repository(AiRagOptions? options = null)
        => new(_fsql, TimeProvider.System, Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>(), Substitute.For<IDocumentKnowledgeImportGuard>(),
            Options.Create(options ?? new AiRagOptions()), NullLogger<AiKnowledgeRepository>.Instance);

    private async Task DropFullTextIndexAsync()
    {
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_ai");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_ad");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS ai_knowledge_chunk_fts_au");
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TABLE IF EXISTS ai_knowledge_chunk_fts");
    }

    private async Task SeedReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = TargetId;
        document.ChunkCount = 2;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = TargetId,
            KnowledgeId = KnowledgeId,
            DocumentId = DocumentId,
            IndexGeneration = 1,
            Attempts = 1,
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding"
        }).ExecuteAffrowsAsync();
        var first = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "知识库权限说明", 3,
            Bytes(1, 0), 1, TargetId);
        var second = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 2, "MudAdmin 2026 版本说明", 3,
            Bytes(0, 1), 1, TargetId);
        first.Id = 300;
        second.Id = 301;
        await _fsql.Insert(new[] { first, second }).ExecuteAffrowsAsync();
    }

    private static byte[] Bytes(float x, float y)
        => MemoryMarshal.AsBytes(new float[] { x, y }.AsSpan()).ToArray();
}
