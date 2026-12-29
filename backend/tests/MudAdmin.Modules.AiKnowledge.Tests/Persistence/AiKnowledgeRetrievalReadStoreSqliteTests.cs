using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Runtime.InteropServices;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

public sealed class AiKnowledgeRetrievalReadStoreSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_metadata_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeRetrievalReadStoreSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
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
    public async Task 文档元数据过滤后关键词通道只召回命中文档()
    {
        await SeedAsync();
        var readStore = ReadStore();
        var keywordSearch = KeywordSearch();

        var rows = await readStore.ListDocumentMetadataAsync([KnowledgeId]);
        Assert.Equal(2, rows.Count);

        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("level", AiMetadataOperators.Equal, "内部"),
        ]);
        var filtered = MetadataFilterEvaluator.Evaluate(rows, filter);
        Assert.True(filtered.Applied);
        Assert.Equal([201L], filtered.DocumentIds);

        var tokens = AiKnowledgeKeywordSearch.Tokenize("知识库权限");
        var hits = await keywordSearch.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限",
            filtered.DocumentIds);
        Assert.Equal([301L], hits.Select(hit => hit.ChunkId));

        // 不传文档范围时两个文档都应命中，证明收窄来自元数据过滤而非查询本身。
        var unfiltered = await keywordSearch.ListKeywordChunksAsync([KnowledgeId], tokens, 10, "知识库权限");
        Assert.Equal(2, unfiltered.Count);
    }

    private AiKnowledgeRetrievalReadStore ReadStore() => new(_fsql);

    private AiKnowledgeKeywordSearchReader KeywordSearch()
    {
        var options = new AiRagOptions();
        return new(_fsql, [new SqliteFtsKeywordSearchDialect(), new LikeKeywordSearchDialect()],
            Options.Create(options), new AiKeywordQueryNormalizer(Options.Create(options)),
            NullLogger<AiKnowledgeKeywordSearchReader>.Instance);
    }

    private async Task SeedAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();

        await InsertDocumentAsync(200, 400, 300, """{"level":"公开"}""");
        await InsertDocumentAsync(201, 401, 301, """{"level":"内部"}""");
    }

    private async Task InsertDocumentAsync(long documentId, long targetId, long chunkId, string metaFieldsJson)
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, documentId + 1, $"文件{documentId}.txt",
            "text/plain", 10, 7, $"T{Guid.NewGuid():N}");
        document.Id = documentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = targetId;
        document.ChunkCount = 1;
        document.MetaFieldsJson = metaFieldsJson;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = targetId,
            KnowledgeId = KnowledgeId,
            DocumentId = documentId,
            IndexGeneration = 1,
            Attempts = 1,
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = "embedding"
        }).ExecuteAffrowsAsync();
        var chunk = AiKnowledgeChunk.Create(documentId, KnowledgeId, 1, "知识库权限说明", 3,
            Bytes(1, 0), 1, targetId);
        chunk.Id = chunkId;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    private static byte[] Bytes(float x, float y)
        => MemoryMarshal.AsBytes(new float[] { x, y }.AsSpan()).ToArray();
}
