using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiKnowledgeRetrievalSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_retrieval_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly BuiltInVectorStore _vectorStore;

    public AiKnowledgeRetrievalSqliteTests()
    {
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeVectorOutbox>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeVectorDelete>();
        _fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        _vectorStore = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }));
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 内置向量检索应按余弦相似度排序并只返回就绪文档()
    {
        await SeedReadyDocumentAsync();
        var matches = await _vectorStore.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId]));

        Assert.Equal(2, matches.Count);
        Assert.Equal(300, matches[0].ChunkId);
        Assert.Equal(1d, matches[0].Score, 6);
        Assert.Equal(301, matches[1].ChunkId);
        Assert.Equal(0d, matches[1].Score, 6);

        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument { Status = AiKnowledgeDocumentStatus.Processing })
            .Where(a => a.Id == DocumentId).ExecuteAffrowsAsync();
        Assert.Empty(await _vectorStore.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId])));
    }

    [Fact]
    public async Task 内置向量检索应拒绝维度不一致和零向量()
    {
        await SeedReadyDocumentAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _vectorStore.SearchAsync("collection", new float[] { 1 }, 10, new AiVectorFilter([KnowledgeId])));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _vectorStore.SearchAsync("collection", new float[] { 0, 0 }, 10, new AiVectorFilter([KnowledgeId])));
    }

    [Fact]
    public async Task 检索器应注入知识上下文并按阈值和字符预算返回引用()
    {
        await SeedReadyDocumentAsync();
        var retriever = CreateRetriever();

        var result = await retriever.RetrieveAsync(Request(threshold: 0.1, maxContextChars: 1_000));

        var citation = Assert.Single(result.Citations);
        Assert.Equal(300, citation.ChunkId);
        Assert.Equal("第一段", citation.Snippet);
        Assert.Equal(1d, citation.Score, 6);
        var message = Assert.Single(result.ContextMessages);
        Assert.Equal("system", message.Role);
        Assert.Contains("<knowledge_context>", message.Content);
        Assert.Contains("[引用1]", message.Content);

        var noHit = await retriever.RetrieveAsync(Request(threshold: 0.99, question: "无命中问题"));
        Assert.Empty(noHit.ContextMessages);
        Assert.Empty(noHit.Citations);
    }

    [Fact]
    public async Task 检索器应只把实际进入上下文的片段列为引用()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Content, new string('文', 480))
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        var retriever = CreateRetriever();

        var result = await retriever.RetrieveAsync(Request(threshold: 0, maxContextChars: 500));

        Assert.Single(result.Citations);
        Assert.True(result.ContextMessages[0].Content.Length <= 500);
    }

    [Fact]
    public async Task 历史引用应校验发布版本知识绑定文档状态和知识库状态()
    {
        await SeedReadyDocumentAsync();
        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.GetIdsAsync(200, Arg.Any<CancellationToken>()).Returns([KnowledgeId]);
        var versions = Substitute.For<IAiAgentVersionDirectory>();
        versions.ListActiveVersionsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new AiAgentVersionReference(100, "agent", "智能体", 200, 1, "Published")
        ]);
        var checker = new AiCitationAccessChecker(_fsql, knowledgeStore, versions,
            AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(7)));
        var citation = new AiChatCitation(KnowledgeId, "知识库", DocumentId, "文件.txt", 300, 1, "片段", 1);

        Assert.Equal([citation], await checker.FilterAsync(7, 100, 200, [citation]));

        await _fsql.Update<AiKnowledgeRow>()
            .Set(a => new AiKnowledgeRow { Status = AiKnowledgeStatus.Disabled })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        Assert.Empty(await checker.FilterAsync(7, 100, 200, [citation]));

        await _fsql.Update<AiKnowledgeRow>()
            .Set(a => new AiKnowledgeRow { Status = AiKnowledgeStatus.Enabled })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        Assert.Empty(await checker.FilterAsync(7, 101, 200, [citation]));
        Assert.Empty(await checker.FilterAsync(7, 100, 201, [citation]));
        Assert.Empty(await checker.FilterAsync(7, 100, 200,
            [citation with { DocumentId = DocumentId + 1 }]));
    }

    private AiKnowledgeRetriever CreateRetriever()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.FindUnavailableAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<long>());
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var embeddings = Substitute.For<IEmbeddingClient>();
        embeddings.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                ReadOnlyMemory<float> vector = call.ArgAt<IReadOnlyList<string>>(1)[0] == "无命中问题"
                    ? new float[] { 1, -1 }
                    : new float[] { 1, 0 };
                return new AiEmbeddingResult(ModelKey, 2, [vector]);
            });
        var repository = new AiKnowledgeRepository(_fsql, TimeProvider.System,
            Substitute.For<ICurrentUser>(), Substitute.For<IDataScopeService>(),
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()));
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>()).Returns(_vectorStore);
        return new AiKnowledgeRetriever(repository, catalog, models, embeddings, resolver,
            Options.Create(new AiRagOptions()));
    }

    private static AiKnowledgeRetrievalRequest Request(double threshold, int maxContextChars = 24_000,
        string question = "问题")
        => new(7, 100, 200, question, [KnowledgeId], new AiAgentKnowledgeConfig(Threshold: threshold), maxContextChars);

    private async Task SeedReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 7);
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.txt", "text/plain", 10, 7);
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = 400;
        document.ChunkCount = 2;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        await _fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = 400,
            KnowledgeId = KnowledgeId,
            DocumentId = DocumentId,
            IndexGeneration = 1,
            Attempts = 1,
            Provider = AiVectorStoreOptions.BuiltIn,
            CollectionName = "collection",
            Dimension = 2,
            EmbeddingModelKey = ModelKey
        }).ExecuteAffrowsAsync();
        var first = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 1, "第一段", 3, Bytes(1, 0), 1, 400);
        var second = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 2, "第二段", 3, Bytes(0, 1), 1, 400);
        first.Id = 300;
        second.Id = 301;
        await _fsql.Insert(new[] { first, second }).ExecuteAffrowsAsync();
    }

    private static byte[] Bytes(float x, float y)
        => MemoryMarshal.AsBytes(new float[] { x, y }.AsSpan()).ToArray();
}
