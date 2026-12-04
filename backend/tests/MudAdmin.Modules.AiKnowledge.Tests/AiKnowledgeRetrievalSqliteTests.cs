using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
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
    private readonly IRerankClient _rerank = Substitute.For<IRerankClient>();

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
        // 与宿主启动期一致：先建 FTS5 表与触发器，随后插入的分段由触发器同步索引。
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
    public async Task 无授权用户不应检索到他人知识库()
    {
        await SeedReadyDocumentAsync();

        var result = await CreateRetriever(userId: 8).RetrieveAsync(Request(threshold: 0.1));

        Assert.Empty(result.ContextMessages);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 资源授权用户应可检索非本人知识库()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Insert(new ResourceGrant
        {
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = KnowledgeId,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = 8,
            Actions = AiKnowledgeResourceAccess.ReadBit
        }).ExecuteAffrowsAsync();

        var result = await CreateRetriever(userId: 8).RetrieveAsync(Request(threshold: 0.1));

        Assert.Single(result.Citations);
        Assert.Contains("第一段", result.ContextMessages[0].Content);
    }

    [Fact]
    public async Task 混合检索应召回到向量阈值之外的关键词分段()
    {
        await SeedReadyDocumentAsync();

        var hybrid = await CreateRetriever().RetrieveAsync(Request(threshold: 0.5, question: "第二段"));
        Assert.Contains(hybrid.Citations, a => a.ChunkId == 301);
        Assert.Contains("第二段", hybrid.ContextMessages[0].Content);

        var vectorOnly = await CreateRetriever(options: new AiRagOptions { HybridSearchEnabled = false })
            .RetrieveAsync(Request(threshold: 0.5, question: "第二段"));
        Assert.DoesNotContain(vectorOnly.Citations, a => a.ChunkId == 301);
    }

    [Fact]
    public async Task 关键词通道强制LIKE时仍应与向量融合()
    {
        await SeedReadyDocumentAsync();

        var result = await CreateRetriever(options: new AiRagOptions
            {
                HybridSearchMode = AiRagOptions.HybridSearchModeLike
            })
            .RetrieveAsync(Request(threshold: 0.5, question: "第二段"));

        Assert.Contains(result.Citations, a => a.ChunkId == 301);
        Assert.Contains("第二段", result.ContextMessages[0].Content);
    }

    [Fact]
    public async Task 配置重排模型应按重排分数排序()
    {
        await SeedReadyDocumentAsync();
        _rerank.RerankAsync("rerank", "问题", Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiRerankResult([new AiRerankItem(1, 0.9), new AiRerankItem(0, 0.1)]));

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));

        Assert.Equal(2, result.Citations.Count);
        Assert.Equal(301, result.Citations[0].ChunkId);
        Assert.Equal(0.9, result.Citations[0].Score, 6);
        Assert.Equal(300, result.Citations[1].ChunkId);
        await _rerank.Received(1).RerankAsync("rerank", "问题", Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重排调用失败应降级为融合原顺序()
    {
        await SeedReadyDocumentAsync();
        _rerank.RerankAsync("rerank", Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiRerankResult>(new ServiceException("重排服务不可用")));

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));

        Assert.Equal(2, result.Citations.Count);
        Assert.Equal(300, result.Citations[0].ChunkId);
    }

    [Fact]
    public async Task 未配置重排模型或关闭重排开关不应调用重排()
    {
        await SeedReadyDocumentAsync();

        await CreateRetriever().RetrieveAsync(Request(threshold: 0));
        await _rerank.DidNotReceive().RerankAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

        await CreateRetriever(options: new AiRagOptions { RerankEnabled = false })
            .RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));
        await _rerank.DidNotReceive().RerankAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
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

    [Fact]
    public async Task 引用行应带出token与位置且分段向量可批量读取()
    {
        await SeedReadyDocumentAsync();
        var currentUser = new FixedAiUser(7);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, TimeProvider.System, currentUser, accessGuard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);

        var rows = await repository.ListReadyCitationRowsAsync([300L, 301L]);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(3, row.TokenCount);
            Assert.Equal(0, row.StartPosition);
            Assert.Equal(0, row.EndPosition);
        });

        var vectors = await repository.ListChunkVectorsAsync([300L, 301L]);
        Assert.Equal(2, vectors.Count);
        Assert.Equal(2, vectors[300].Length);
        Assert.Equal(2, vectors[301].Length);
    }

    [Fact]
    public async Task 父子分块命中子块应以父块正文喂上下文()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.ParentContent, new string('父', 300))
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0.1, maxContextChars: 1_000));

        var citation = Assert.Single(result.Citations);
        Assert.Equal("第一段", citation.Snippet);
        Assert.Contains(new string('父', 300), result.ContextMessages[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 父子分块同一父块多子块命中应只喂一次父块正文()
    {
        await SeedReadyDocumentAsync();
        var parent = new string('父', 120);
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.ParentContent, parent)
            .Where(a => a.Id == 300 || a.Id == 301).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0, maxContextChars: 1_000));

        Assert.Single(result.Citations);
        Assert.Equal(1, result.ContextMessages[0].Content.Split(parent, StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task 后处理开关关闭时应保留融合原顺序与全部候选()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Vector, Bytes(1, 0))
            .Where(a => a.Id == 301).ExecuteAffrowsAsync();
        var disabled = new AiRagOptions
        {
            EnableRedundancyFilter = false,
            EnableMmr = false,
            EnableLostInMiddle = false,
            MaxContextTokens = 0
        };

        var baseline = await CreateRetriever(options: disabled)
            .RetrieveAsync(Request(threshold: 0, maxContextChars: 1_000));
        Assert.Equal([300L, 301L], baseline.Citations.Select(citation => citation.ChunkId).ToArray());

        var deduped = await CreateRetriever().RetrieveAsync(Request(threshold: 0, maxContextChars: 1_000));
        Assert.Single(deduped.Citations);
    }

    private AiKnowledgeRetriever CreateRetriever(long userId = 7, AiRagOptions? options = null)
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
        var currentUser = new FixedAiUser(userId);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var repository = new AiKnowledgeRepository(_fsql, TimeProvider.System, currentUser, accessGuard,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(options ?? new AiRagOptions()),
            NullLogger<AiKnowledgeRepository>.Instance);
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>()).Returns(_vectorStore);
        return new AiKnowledgeRetriever(repository, catalog, models, embeddings, _rerank, resolver, accessGuard,
            Options.Create(options ?? new AiRagOptions()), Substitute.For<ILogger<AiKnowledgeRetriever>>());
    }

    private static AiKnowledgeRetrievalRequest Request(double threshold, int maxContextChars = 24_000,
        string question = "问题", string? rerankModelKey = null)
        => new(7, 100, 200, question, [KnowledgeId],
            new AiAgentKnowledgeConfig(Threshold: threshold, RerankModelKey: rerankModelKey), maxContextChars);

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
