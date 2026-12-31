using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute.ExceptionExtensions;
using NSubstitute;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;
namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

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
        _vectorStore = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            Options.Create(new AiRagOptions()),
            NullLogger<BuiltInVectorStore>.Instance);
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
    public async Task 内置向量检索应跳过维度不一致并拒绝零向量()
    {
        await SeedReadyDocumentAsync();

        var logger = new CapturingLogger();
        var store = new BuiltInVectorStore(_fsql,
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            Options.Create(new AiRagOptions()), logger);
        Assert.Empty(await store.SearchAsync("collection", new float[] { 1 }, 10,
            new AiVectorFilter([KnowledgeId])));
        Assert.Contains(logger.Warnings, warning => warning.Contains("维度不一致", StringComparison.Ordinal));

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
        // 默认加权融合（向量权重 0.3）：仅向量命中的融合分 = 0.3 × 余弦 1.0。
        Assert.Equal(0.3, citation.Score, 6);
        var message = Assert.Single(result.ContextMessages);
        Assert.Equal("system", message.Role);
        Assert.Contains("<knowledge_context>", message.Content);
        Assert.Contains("[ID:1]", message.Content);

        // 关闭降级以隔离"阈值过滤"本身的语义（降级行为由专门用例覆盖）。
        var noHit = await CreateRetriever(options: new AiRagOptions { EmptyRetryEnabled = false })
            .RetrieveAsync(Request(threshold: 0.99, question: "无命中问题"));
        Assert.Empty(noHit.ContextMessages);
        Assert.Empty(noHit.Citations);
    }

    [Fact]
    public async Task 注入片段超出token预算时应从低分端裁剪()
    {
        await SeedReadyDocumentAsync();
        // 两个分段各 3 token，预算 4：候选按分数降序，低分的第二段被裁掉。
        var preview = await CreatePreviewer(options: new AiRagOptions { CitationContextTokenBudget = 4 })
            .PreviewAsync(PreviewRequest(includeTrace: true, threshold: 0));

        var item = Assert.Single(preview.Items);
        Assert.Equal(300, item.ChunkId);
        Assert.Contains(preview.Trace!.Stages,
            stage => stage.Stage == "context" && stage.Note != null
                     && stage.Note.StartsWith("token预算裁剪", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 空结果降级应放宽阈值并二次召回()
    {
        await SeedReadyDocumentAsync();

        var result = await CreateRetriever()
            .RetrieveAsync(Request(threshold: 0.99, question: "无命中问题"));

        var citation = Assert.Single(result.Citations);
        Assert.Equal(300, citation.ChunkId);
    }

    [Fact]
    public async Task 二次仍空时不应伪造命中()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Delete<AiKnowledgeChunk>().Where(a => a.DocumentId == DocumentId)
            .ExecuteAffrowsAsync();

        var preview = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true));

        Assert.Empty(preview.Items);
        var retries = preview.Trace!.Stages.Where(stage => stage.Stage == "degraded_retry").ToArray();
        Assert.NotEmpty(retries);
        Assert.All(retries, stage => Assert.Equal(0, stage.After));
    }

    [Fact]
    public async Task 三级降级纯向量兜底应放宽阈值到零并召回()
    {
        await SeedReadyDocumentAsync();

        // 「无命中问题」的查询向量余弦 0.7071：高于首轮 0.9、低于放宽后的 0.72，只有纯向量兜底能命中。
        var preview = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true, threshold: 0.9,
            query: "无命中问题"));

        var citation = Assert.Single(preview.Items);
        Assert.Equal(300, citation.ChunkId);
        var retries = preview.Trace!.Stages.Where(stage => stage.Stage == "degraded_retry").ToArray();
        Assert.Equal(2, retries.Length);
        Assert.Contains(retries, stage => stage.Note?.Contains("纯向量兜底", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task 库级RankFeature开启时应按块重要度加分()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => a.RankFeatureEnabled, true)
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.Page, 1)
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0.1, maxContextChars: 1_000));

        var citation = Assert.Single(result.Citations);
        // 融合分 0.3（仅向量命中）+ 首页块 0.5。
        Assert.Equal(0.8, citation.Score, 6);
    }

    [Fact]
    public async Task 库级RankFeature应命中重要元数据标签并加权()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => a.RankFeatureEnabled, true)
            .Set(a => a.MetadataSchemaJson, """[{"key":"dept","important":true}]""")
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.MetaFieldsJson, """{"dept":"财务"}""")
            .Where(a => a.Id == DocumentId).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0.1, maxContextChars: 1_000,
            question: "财务制度"));

        var citation = Assert.Single(result.Citations);
        // 融合分 0.3 + 标签权重 10 × 标签相似度 1.0。
        Assert.Equal(10.3, citation.Score, 6);
    }

    [Fact]
    public async Task 预览的元数据过滤字段不在库级Schema时应拒绝()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { MetadataSchemaJson = """[{"key":"dept"}]""" })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreatePreviewer().PreviewAsync(
            PreviewRequest(includeTrace: false) with
            {
                MetadataFilter = new AiMetadataFilter(
                    [new AiMetadataFilterCondition("missing", "=", "x")])
            }));

        Assert.Contains("missing", exception.Message);
        Assert.Contains("dept", exception.Message);
    }

    [Fact]
    public async Task 预览的元数据过滤枚举越界应拒绝()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { MetadataSchemaJson = """[{"key":"dept","enum":["财务","研发"]}]""" })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreatePreviewer().PreviewAsync(
            PreviewRequest(includeTrace: false) with
            {
                MetadataFilter = new AiMetadataFilter(
                    [new AiMetadataFilterCondition("dept", "in", "财务,法务")])
            }));

        Assert.Contains("法务", exception.Message);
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
    public async Task 库级纯向量开关应跳过关键词召回()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { VectorOnly = true })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0.5, question: "第二段"));
        Assert.DoesNotContain(result.Citations, a => a.ChunkId == 301);

        var preview = await CreatePreviewer().PreviewAsync(new AiKnowledgePreviewBo
        {
            KnowledgeIds = [KnowledgeId],
            Query = "第二段",
            TopK = 5,
            Threshold = 0.5,
            IncludeTrace = true
        });
        var keyword = Assert.Single(preview.Trace!.Channels, channel => channel.Channel == "keyword");
        Assert.Equal(0, keyword.HitCount);
        Assert.Equal("可见知识库均为纯向量模式", keyword.FallbackReason);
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
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(new AiRerankResult([new AiRerankItem(1, 0.9), new AiRerankItem(0, 0.1)]));

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));

        Assert.Equal(2, result.Citations.Count);
        Assert.Equal(301, result.Citations[0].ChunkId);
        // rerank 原始分 0.9/0.1 先 min-max 归一化到 [0,1] 再参与排序，因此对外分数是 1.0。
        Assert.Equal(1.0, result.Citations[0].Score, 6);
        Assert.Equal(300, result.Citations[1].ChunkId);
        await _rerank.Received(1).RerankAsync("rerank", "问题", Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<int>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重排调用失败应降级为融合原顺序()
    {
        await SeedReadyDocumentAsync();
        _rerank.RerankAsync("rerank", Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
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
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());

        await CreateRetriever(options: new AiRagOptions { RerankEnabled = false })
            .RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));
        await _rerank.DidNotReceive().RerankAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 检索器只消费请求配置而不读库级重排默认值()
    {
        await SeedReadyDocumentAsync();
        // 库级字段存在只用于库内问答/预览的默认值装配（由 ScopeResolver 完成），
        // 检索器自身不得把它当作隐式配置——否则会破坏“作用域配置是唯一读取点”的不变量。
        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => a.RerankModelKey, "rerank")
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0));

        Assert.Equal(2, result.Citations.Count);
        await _rerank.DidNotReceive().RerankAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调试信息应区分未配置重排与重排总开关关闭()
    {
        await SeedReadyDocumentAsync();
        _rerank.RerankAsync("rerank", Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(new AiRerankResult([new AiRerankItem(0, 0.9), new AiRerankItem(1, 0.1)]));

        var unconfigured = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true));
        Assert.Contains(unconfigured.Trace!.Stages,
            stage => stage.Stage == "rerank" && stage.Note == "未配置重排模型，按融合顺序截断");

        var switchOff = await CreatePreviewer(options: new AiRagOptions { RerankEnabled = false })
            .PreviewAsync(PreviewRequest(includeTrace: true, rerankModelKey: "rerank"));
        Assert.Contains(switchOff.Trace!.Stages,
            stage => stage.Stage == "rerank" && stage.Note == "重排总开关已关闭，按融合顺序截断");

        var enabled = await CreatePreviewer()
            .PreviewAsync(PreviewRequest(includeTrace: true, rerankModelKey: "rerank"));
        Assert.Contains(enabled.Trace!.Stages, stage => stage.Stage == "rerank" && stage.Note == null);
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

        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { Status = AiKnowledgeStatus.Disabled })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        Assert.Empty(await checker.FilterAsync(7, 100, 200, [citation]));

        await _fsql.Update<AiKnowledgeBase>()
            .Set(a => new AiKnowledgeBase { Status = AiKnowledgeStatus.Enabled })
            .Where(a => a.Id == KnowledgeId).ExecuteAffrowsAsync();
        Assert.Empty(await checker.FilterAsync(7, 101, 200, [citation]));
        Assert.Empty(await checker.FilterAsync(7, 100, 201, [citation]));
        Assert.Empty(await checker.FilterAsync(7, 100, 200,
            [citation with { DocumentId = DocumentId + 1 }]));
    }

    [Fact]
    public async Task 空正文语义占位块不应通过历史引用核查()
    {
        await SeedReadyDocumentAsync();
        ///：历史复核与当轮绑定同口径，空正文块不得出现在可核查引用里。
        var placeholder = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 3, string.Empty, 0,
            Bytes(1, 0), 1, 400, keywords: "系统架构示意图",
            semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription);
        placeholder.Id = 302;
        await _fsql.Insert(placeholder).ExecuteAffrowsAsync();

        var knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        knowledgeStore.GetIdsAsync(200, Arg.Any<CancellationToken>()).Returns([KnowledgeId]);
        var versions = Substitute.For<IAiAgentVersionDirectory>();
        versions.ListActiveVersionsAsync(Arg.Any<CancellationToken>())
            .Returns([new AiAgentVersionReference(100, "agent", "智能体", 200, 1, "Published")]);
        var checker = new AiCitationAccessChecker(_fsql, knowledgeStore, versions,
            AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(7)));
        var empty = new AiChatCitation(KnowledgeId, "知识库", DocumentId, "文件.txt", 302, 3, "（空正文）", 1);

        Assert.Empty(await checker.FilterAsync(7, 100, 200, [empty]));
    }

    [Fact]
    public async Task 引用行应带出token与位置且分段向量可批量读取()
    {
        await SeedReadyDocumentAsync();
        var currentUser = new FixedAiUser(7);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var readStore = new AiKnowledgeRetrievalReadStore(_fsql);

        var rows = await readStore.ListReadyCitationRowsAsync([300L, 301L]);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(3, row.TokenCount);
            Assert.Equal(0, row.StartPosition);
            Assert.Equal(0, row.EndPosition);
        });

        var vectors = await readStore.ListChunkVectorsAsync([300L, 301L]);
        Assert.Equal(2, vectors.Count);
        Assert.Equal(2, vectors[300].Length);
        Assert.Equal(2, vectors[301].Length);
    }

    [Fact]
    public async Task 引用行应带出块级多模态引用JSON()
    {
        await SeedReadyDocumentAsync();
        var mediaJson =
            """[{"sourceOssId":700,"page":1,"startPosition":0,"endPosition":4,"anchorText":"图形说明","thumbnailOssId":900}]""";
        await _fsql.Update<AiKnowledgeChunk>().Set(a => a.MediaRefsJson, mediaJson)
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        var readStore = new AiKnowledgeRetrievalReadStore(_fsql);

        var rows = await readStore.ListReadyCitationRowsAsync([300L]);

        Assert.Equal(mediaJson, Assert.Single(rows).MediaRefsJson);
    }

    [Fact]
    public async Task 隐藏父行不应进入向量检索候选()
    {
        await SeedReadyDocumentAsync();
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.IsVisible, false)
            .Set(a => a.Vector, Array.Empty<byte>())
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();

        var matches = await _vectorStore.SearchAsync("collection", new float[] { 1, 0 }, 10,
            new AiVectorFilter([KnowledgeId]));

        Assert.Equal([301L], matches.Select(match => match.ChunkId));
    }

    [Fact]
    public async Task 检索命中子块时上下文喂子块正文()
    {
        await SeedReadyDocumentAsync();

        var result = await CreateRetriever().RetrieveAsync(Request(threshold: 0, maxContextChars: 1_000));

        Assert.NotEmpty(result.Citations);
        Assert.Contains("第一段", result.ContextMessages[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 父子命中的子块应去重并喂父块正文()
    {
        await SeedReadyDocumentAsync();
        // 同一父块下两个命中子块：应聚合为一条候选喂父块正文，引用仍指向最高分子块。
        var parent = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 3, "父块正文完整内容", 8, [],
            1, 400, parentKey: "p1", isVisible: false);
        parent.Id = 299;
        await _fsql.Update<AiKnowledgeChunk>()
            .Set(a => a.ParentKey, "p1")
            .Where(a => a.Id == 300).ExecuteAffrowsAsync();
        var sibling = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 4, "子块二", 3, Bytes(1, 0), 1, 400,
            parentKey: "p1");
        sibling.Id = 302;
        await _fsql.Insert(new[] { parent, sibling }).ExecuteAffrowsAsync();

        var options = new AiRagOptions
        {
            EnableRedundancyFilter = false,
            EnableMmr = false,
            EnableLostInMiddle = false,
            MaxContextTokens = 0
        };
        var result = await CreateRetriever(options: options)
            .RetrieveAsync(Request(threshold: 0.1, maxContextChars: 1_000));

        var citation = Assert.Single(result.Citations);
        Assert.Equal(300, citation.ChunkId);
        Assert.Contains("父块正文完整内容", result.ContextMessages[0].Content, StringComparison.Ordinal);
        Assert.DoesNotContain("子块二", result.ContextMessages[0].Content, StringComparison.Ordinal);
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

    [Fact]
    public async Task 检索应记录总耗时与召回指标()
    {
        await SeedReadyDocumentAsync();
        var metrics = new MetricsRecorder();
        using (metrics)
        {
            await CreateRetriever().RetrieveAsync(Request(threshold: 0.1));

            Assert.True(metrics.HistogramCount("retrieval.duration") >= 1);
            Assert.True(metrics.HistogramCount("retrieval.embed.duration") >= 1);
            Assert.True(metrics.HistogramCount("retrieval.context.tokens") >= 1);
            Assert.True(metrics.CounterSum("retrieval.vector.recall.count") >= 1);
            Assert.True(metrics.CounterSum("retrieval.fused.count") >= 1);
            Assert.Equal(0, metrics.CounterSum("retrieval.unavailable.count"));
        }
    }

    [Fact]
    public async Task 重排降级应只记录降级计数而不记录重排耗时()
    {
        await SeedReadyDocumentAsync();
        _rerank.RerankAsync("rerank", Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<int>(),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiRerankResult>(new ServiceException("重排服务不可用")));
        var metrics = new MetricsRecorder();
        using (metrics)
        {
            await CreateRetriever().RetrieveAsync(Request(threshold: 0, rerankModelKey: "rerank"));

            Assert.Equal(1, metrics.CounterSum("retrieval.rerank.fallback.count"));
            Assert.Equal(0, metrics.HistogramCount("retrieval.rerank.duration"));
        }
    }

    [Fact]
    public async Task 扩展变体应参与向量召回()
    {
        await SeedReadyDocumentAsync();
        var embeddings = new StubEmbeddingClient();
        var retriever = CreateRetriever(options: PlainOptions(), embeddingClient: embeddings);

        // 只有原问题：向量 [1,0] 只命中分段 300（分段 301 余弦为 0，被阈值 0.5 过滤）。
        var baseline = await retriever.RetrieveAsync(Request(threshold: 0.5));
        Assert.DoesNotContain(baseline.Citations, a => a.ChunkId == 301);

        var expanded = await retriever.RetrieveAsync(
            Request(threshold: 0.5) with { AlternativeQueries = ["变体", "问题", "  "] });

        // 变体与原问题在一次 embedding 调用里批量送检；空白与重复变体被剔除。
        Assert.Contains(expanded.Citations, a => a.ChunkId == 301);
        Assert.Equal(2, embeddings.Calls.Count);
        Assert.Equal(["问题"], embeddings.Calls[0]);
        Assert.Equal(["问题", "变体"], embeddings.Calls[1]);
    }

    [Fact]
    public async Task 命中缓存的查询向量不应重复调用Embedding()
    {
        await SeedReadyDocumentAsync();
        var embeddings = new StubEmbeddingClient();
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, CachedEmbedding>>(
                new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal)
                {
                    [EmbeddingCacheKeyFactory.Key(ModelKey, null, "问题")] =
                        new CachedEmbedding(new float[] { 1, 0 }, null, false)
                }));

        var result = await CreateRetriever(options: PlainOptions(), embeddingCache: cache,
            embeddingClient: embeddings).RetrieveAsync(Request(threshold: 0.1));

        Assert.Single(result.Citations);
        Assert.Empty(embeddings.Calls);
        await cache.DidNotReceive().SetManyAsync(Arg.Any<string>(),
            Arg.Any<IReadOnlyDictionary<string, CachedEmbedding>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 缓存读写异常不应阻断检索()
    {
        await SeedReadyDocumentAsync();
        var embeddings = new StubEmbeddingClient();
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("缓存不可用"));
        cache.SetManyAsync(ModelKey, Arg.Any<IReadOnlyDictionary<string, CachedEmbedding>>(),
                Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("缓存不可用"));

        var result = await CreateRetriever(options: PlainOptions(), embeddingCache: cache,
            embeddingClient: embeddings).RetrieveAsync(Request(threshold: 0.1));

        Assert.Single(result.Citations);
        Assert.Single(embeddings.Calls);
    }

    [Fact]
    public async Task 缓存维度不符时不应复用旧向量()
    {
        await SeedReadyDocumentAsync();
        var embeddings = new StubEmbeddingClient();
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, CachedEmbedding>>(
                new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal)
                {
                    [EmbeddingCacheKeyFactory.Key(ModelKey, null, "问题")] =
                        new CachedEmbedding(new float[] { 1, 0, 0 }, null, false)
                }));

        var result = await CreateRetriever(options: PlainOptions(), embeddingCache: cache,
            embeddingClient: embeddings).RetrieveAsync(Request(threshold: 0.1));

        Assert.Single(result.Citations);
        Assert.Single(embeddings.Calls);
    }

    /// <summary>测试装饰器：在真实内置库外叠加索引形态自报端口，验证 trace 的索引诊断链路。</summary>
    private sealed class InspectingVectorStore(IVectorStore inner, AiVectorIndexInfo info)
        : IVectorStore, IVectorIndexInspector
    {
        public string Provider => inner.Provider;

        public Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
            => inner.EnsureCollectionAsync(collection, ct);

        public Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records, CancellationToken ct = default)
            => inner.UpsertAsync(collection, records, ct);

        public Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
            => inner.DeleteAsync(collection, ids, ct);

        public Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
            => inner.DeleteByFilterAsync(collection, filter, ct);

        public Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
            int topK, AiVectorFilter filter, CancellationToken ct = default)
            => inner.SearchAsync(collection, query, topK, filter, ct);

        public Task<bool> IsHealthyAsync(CancellationToken ct = default) => inner.IsHealthyAsync(ct);

        public Task<AiVectorIndexInfo> DescribeAsync(string collection, int dimension, CancellationToken ct = default)
            => Task.FromResult(info);
    }

    private sealed class CapturingLogger : ILogger<BuiltInVectorStore>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private static AiRagOptions PlainOptions() => new()
    {
        HybridSearchEnabled = false,
        EnableRedundancyFilter = false,
        EnableMmr = false,
        EnableLostInMiddle = false,
        MaxContextTokens = 0
    };

    [Fact]
    public async Task 预览默认不应返回召回调试信息()
    {
        await SeedReadyDocumentAsync();

        var preview = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: false));

        Assert.Single(preview.Items);
        Assert.Null(preview.Trace);
    }

    [Fact]
    public async Task 三路相似度仅在测试模式返回且分量有界()
    {
        await SeedReadyDocumentAsync();

        var plain = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: false));
        Assert.All(plain.Items, item => Assert.Null(item.SimilarityBreakdown));

        var traced = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true));
        var breakdown = Assert.IsType<AiKnowledgeSimilarityBreakdown>(
            Assert.Single(traced.Items).SimilarityBreakdown);
        Assert.InRange(breakdown.Term, 0d, 1d);
        Assert.InRange(breakdown.Vector, 0d, 1d);
        Assert.InRange(breakdown.Hybrid, 0d, 1d);
    }

    [Fact]
    public async Task 开启调试时应返回通道与阶段明细()
    {
        await SeedReadyDocumentAsync();

        var preview = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true));

        var trace = Assert.IsType<AiKnowledgePreviewTrace>(preview.Trace);
        var vector = Assert.Single(trace.Channels,
            channel => channel.Channel.StartsWith("vector:", StringComparison.Ordinal));
        Assert.Equal("vector:embedding:collection", vector.Channel);
        // 阈值 0.1 下只有余弦为 1 的分段 300 留下；分段 301 余弦为 0，被阈值过滤。
        Assert.Equal(1, vector.HitCount);
        Assert.Null(vector.FallbackReason);
        Assert.Contains(trace.Channels, channel => channel.Channel == "keyword");
        Assert.Contains(trace.Stages, stage => stage.Stage == "fusion");
        Assert.Contains(trace.Stages, stage => stage.Stage == "rerank");
        Assert.Contains(trace.Stages, stage => stage.Stage == "context");
        // 任何阶段都只能减少候选，不能凭空变多。
        Assert.All(trace.Stages, stage => Assert.True(stage.After <= stage.Before,
            $"阶段 {stage.Stage} 候选数从 {stage.Before} 增加到 {stage.After}"));
    }

    [Fact]
    public async Task 开启调试时应记录本次命中的向量库与实际索引形态()
    {
        await SeedReadyDocumentAsync();
        var decorated = new InspectingVectorStore(_vectorStore,
            new AiVectorIndexInfo("collection", 2, "exact", "维度超过 HNSW 支持上限"));

        var preview = await CreatePreviewer(vectorStore: decorated).PreviewAsync(PreviewRequest(includeTrace: true));

        Assert.Equal(AiVectorStoreOptions.BuiltIn, preview.Trace!.VectorProvider);
        Assert.Equal("exact", preview.Trace.VectorIndexType);
        Assert.Equal("维度超过 HNSW 支持上限", preview.Trace.HnswSkippedReason);
    }

    [Fact]
    public async Task 关闭混合检索时调试信息应标注关键词通道未启用()
    {
        await SeedReadyDocumentAsync();

        var preview = await CreatePreviewer(options: PlainOptions()).PreviewAsync(PreviewRequest(includeTrace: true));

        var keyword = Assert.Single(preview.Trace!.Channels, channel => channel.Channel == "keyword");
        Assert.Equal(0, keyword.HitCount);
        Assert.Equal("混合检索未启用", keyword.FallbackReason);
    }

    [Fact]
    public async Task 候选不足两条时调试信息应标注后处理被跳过()
    {
        await SeedReadyDocumentAsync();

        var preview = await CreatePreviewer().PreviewAsync(PreviewRequest(includeTrace: true, threshold: 0.5));

        Assert.Contains(preview.Trace!.Stages,
            stage => stage.Stage == "postRetrieval" && stage.Note == "候选不足 2 条，跳过后处理");
    }

    private static AiKnowledgePreviewBo PreviewRequest(bool includeTrace, double threshold = 0.1,
        string? rerankModelKey = null, string query = "问题")
        => new()
        {
            KnowledgeIds = [KnowledgeId],
            Query = query,
            TopK = 5,
            Threshold = threshold,
            RerankModelKey = rerankModelKey,
            IncludeTrace = includeTrace
        };

    private AiKnowledgeRetriever CreateRetriever(long userId = 7, AiRagOptions? options = null,
        IEmbeddingCache? embeddingCache = null, IEmbeddingClient? embeddingClient = null,
        IVectorStore? vectorStore = null)
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var embeddings = embeddingClient ?? Substitute.For<IEmbeddingClient>();
        if (embeddingClient is null)
        {
            embeddings.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    ReadOnlyMemory<float> vector = call.ArgAt<IReadOnlyList<string>>(1)[0] == "无命中问题"
                        ? new float[] { 1, -1 }
                        : new float[] { 1, 0 };
                    return new AiEmbeddingResult(ModelKey, 2, [vector]);
                });
        }
        var currentUser = new FixedAiUser(userId);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var readStore = new AiKnowledgeRetrievalReadStore(_fsql);
        var keywordSearch = KeywordSearch(options ?? new AiRagOptions());
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(vectorStore ?? _vectorStore);
        return AiKnowledgeComposition.CreateRetriever(readStore, keywordSearch, catalog, models, embeddings,
            _rerank, resolver,
            accessGuard, Options.Create(options ?? new AiRagOptions()), embeddingCache: embeddingCache);
    }

    private AiKnowledgePreviewer CreatePreviewer(long userId = 7, AiRagOptions? options = null,
        IEmbeddingCache? embeddingCache = null, IEmbeddingClient? embeddingClient = null,
        IAiKnowledgeQueryExpander? queryExpander = null, IVectorStore? vectorStore = null)
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var embeddings = embeddingClient ?? Substitute.For<IEmbeddingClient>();
        if (embeddingClient is null)
        {
            embeddings.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    ReadOnlyMemory<float> vector = call.ArgAt<IReadOnlyList<string>>(1)[0] == "无命中问题"
                        ? new float[] { 1, -1 }
                        : new float[] { 1, 0 };
                    return new AiEmbeddingResult(ModelKey, 2, [vector]);
                });
        }
        var currentUser = new FixedAiUser(userId);
        var accessGuard = AiKnowledgeAccessGuardFactory.Create(_fsql, currentUser);
        var readStore = new AiKnowledgeRetrievalReadStore(_fsql);
        var keywordSearch = KeywordSearch(options ?? new AiRagOptions());
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(vectorStore ?? _vectorStore);
        return AiKnowledgeComposition.CreatePreviewer(readStore, keywordSearch, catalog, models, embeddings,
            _rerank, resolver,
            accessGuard, Options.Create(options ?? new AiRagOptions()), currentUser,
            queryExpander: queryExpander, embeddingCache: embeddingCache);
    }

    private AiKnowledgeKeywordSearchReader KeywordSearch(AiRagOptions options)
        => new(_fsql, [new SqliteFtsKeywordSearchDialect(), new LikeKeywordSearchDialect()],
            Options.Create(options), new AiKeywordQueryNormalizer(Options.Create(options)),
            NullLogger<AiKnowledgeKeywordSearchReader>.Instance);

    private static AiKnowledgeRetrievalRequest Request(double threshold, int maxContextChars = 24_000,
        string question = "问题", string? rerankModelKey = null)
        => new(7, 100, 200, question, [KnowledgeId],
            new AiAgentKnowledgeConfig(Threshold: threshold, RerankModelKey: rerankModelKey), maxContextChars);

    private async Task SeedReadyDocumentAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 7, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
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

    /// <summary>按文本返回固定向量的 embedding 桩；记录每次调用收到的文本批次。</summary>
    private sealed class StubEmbeddingClient : IEmbeddingClient
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
            AiUsageContext? usage = null, CancellationToken ct = default)
        {
            Calls.Add(inputs.ToArray());
            var vectors = inputs
                .Select(text => (ReadOnlyMemory<float>)(text == "变体" ? new float[] { 0, 1 } : new float[] { 1, 0 }))
                .ToArray();
            return Task.FromResult(new AiEmbeddingResult(modelKey, 2, vectors));
        }
    }

    /// <summary>订阅 <c>MudAdmin.AIKnowledge</c> Meter 的记录器；断言只看本测试期间产生的量。</summary>
    private sealed class MetricsRecorder : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentDictionary<string, long> _counters = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> _histograms = new(StringComparer.Ordinal);

        public MetricsRecorder()
        {
            // 触发静态初始化，保证 Start 之前 instrument 已经发布。
            _ = AiKnowledgeMetrics.RetrievalDuration;
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == AiKnowledgeMetrics.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
                _histograms.AddOrUpdate(instrument.Name, 1, (_, count) => count + 1));
            _listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            {
                if (instrument is Histogram<long>)
                {
                    _histograms.AddOrUpdate(instrument.Name, 1, (_, count) => count + 1);
                }
                else
                {
                    _counters.AddOrUpdate(instrument.Name, measurement, (_, sum) => sum + measurement);
                }
            });
            _listener.Start();
        }

        public long CounterSum(string name) => _counters.GetValueOrDefault(name);

        public int HistogramCount(string name) => _histograms.GetValueOrDefault(name);

        public void Dispose() => _listener.Dispose();
    }
}
