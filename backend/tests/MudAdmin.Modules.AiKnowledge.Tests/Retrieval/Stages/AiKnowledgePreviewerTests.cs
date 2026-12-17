using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class AiKnowledgePreviewerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private const string Collection = "collection";

    [Fact]
    public async Task 开启追踪时应产生通道与阶段且关闭时不产生()
    {
        using var db = new TestSqliteDatabase("previewer_trace");
        var setup = await CreateSetupAsync(db, userId: 7, enableExpansion: false);

        var traced = await setup.Previewer.PreviewAsync(Preview(includeTrace: true), CancellationToken.None);
        var plain = await setup.Previewer.PreviewAsync(Preview(includeTrace: false), CancellationToken.None);

        Assert.NotNull(traced.Trace);
        Assert.NotEmpty(traced.Trace!.Channels);
        Assert.NotEmpty(traced.Trace.Stages);
        Assert.Null(plain.Trace);
        Assert.Equal(300, Assert.Single(traced.Items).ChunkId);
        Assert.Equal(300, Assert.Single(plain.Items).ChunkId);
        Assert.NotNull(Assert.Single(traced.Items).SimilarityBreakdown);
        Assert.Null(Assert.Single(plain.Items).SimilarityBreakdown);
    }

    [Fact]
    public async Task 对话与预览应共用核心但返回不同形态结果()
    {
        using var db = new TestSqliteDatabase("previewer_shared");
        var setup = await CreateSetupAsync(db, userId: 7, enableExpansion: false);

        var retrieval = await setup.Retriever.RetrieveAsync(Request(), CancellationToken.None);
        var preview = await setup.Previewer.PreviewAsync(Preview(includeTrace: false), CancellationToken.None);

        var citation = Assert.Single(retrieval.Citations);
        Assert.Equal(300, citation.ChunkId);
        Assert.Equal("第一段", citation.Snippet);
        Assert.Single(retrieval.ContextMessages);
        var item = Assert.Single(preview.Items);
        Assert.Equal(citation.ChunkId, item.ChunkId);
        Assert.Equal(citation.Snippet, item.Snippet);
        Assert.Null(preview.Trace);
    }

    [Fact]
    public async Task 预览查询扩展应归属真实登录用户并带库级模型()
    {
        using var db = new TestSqliteDatabase("previewer_expand");
        var setup = await CreateSetupAsync(db, userId: 9, enableExpansion: true);
        setup.Expander.ExpandAsync("问题", "chat-model", 9, 0, Arg.Any<CancellationToken>())
            .Returns(["变体一", "变体二"]);
        IReadOnlyList<string>? embeddedInputs = null;
        setup.Embedding.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                embeddedInputs = call.ArgAt<IReadOnlyList<string>>(1);
                return new AiEmbeddingResult(ModelKey, 2,
                    embeddedInputs.Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray());
            });

        var preview = await setup.Previewer.PreviewAsync(Preview(includeTrace: false, enableExpansion: true),
            CancellationToken.None);

        Assert.NotNull(embeddedInputs);
        Assert.Equal(["问题", "变体一", "变体二"], embeddedInputs!);
        Assert.Single(preview.Items);
        await setup.Expander.Received(1).ExpandAsync("问题", "chat-model", 9, 0, Arg.Any<CancellationToken>());
    }

    private static async Task<PreviewSetup> CreateSetupAsync(TestSqliteDatabase db, long userId,
        bool enableExpansion)
    {
        var row = AiKnowledgeRow.Create("测试知识库", null, ModelKey, userId, $"T{Guid.NewGuid():N}");
        row.Id = KnowledgeId;
        await db.Fsql.Insert(row).ExecuteAffrowsAsync();
        var currentUser = new FixedAiUser(userId);
        var guard = AiKnowledgeAccessGuardFactory.Create(db.Fsql, currentUser);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        readStore.ListRetrievalTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeRetrievalTarget(KnowledgeId, DocumentId, 1,
                new AiVectorTargetSnapshot(400, KnowledgeId, DocumentId, 1, 1, AiVectorStoreOptions.BuiltIn,
                    Collection, 2, ModelKey))]);
        readStore.ListQueryExpansionSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeQueryExpansionSetting(KnowledgeId, enableExpansion, "chat-model")]);
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeCitationRow>>(
            [
                new AiKnowledgeCitationRow(300, KnowledgeId, DocumentId, 1, "第一段", "文件.txt", "DOC-1",
                    "测试知识库", 3, 0, 3, null, null, null)
            ]));
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, ReadOnlyMemory<float>>>(
                new Dictionary<long, ReadOnlyMemory<float>>()));
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var embedding = Substitute.For<IEmbeddingClient>();
        embedding.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.ArgAt<IReadOnlyList<string>>(1).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 })
                    .ToArray()));
        var store = Substitute.For<IVectorStore>();
        store.SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(), Arg.Any<AiVectorFilter>(),
                Arg.Any<CancellationToken>())
            .Returns([new AiVectorMatch("300", KnowledgeId, DocumentId, 300, 0.9)]);
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>()).Returns(store);
        var expander = Substitute.For<IAiKnowledgeQueryExpander>();
        var options = Options.Create(new AiRagOptions
        {
            HybridSearchEnabled = false,
            RerankEnabled = false,
            EnableRedundancyFilter = false,
            EnableMmr = false,
            EnableLostInMiddle = false,
            MaxContextTokens = 0
        });
        var pipeline = AiKnowledgeComposition.CreateRetrievalPipeline(readStore,
            Substitute.For<IAiKnowledgeKeywordSearch>(), catalog, models, embedding,
            Substitute.For<IRerankClient>(), resolver, guard, options, expander);
        return new PreviewSetup(new AiKnowledgeRetriever(pipeline),
            new AiKnowledgePreviewer(pipeline, new AiKnowledgePreviewMapper(readStore), currentUser),
            expander, embedding);
    }

    private static AiKnowledgePreviewBo Preview(bool includeTrace, bool enableExpansion = false)
        => new()
        {
            KnowledgeIds = [KnowledgeId],
            Query = "问题",
            TopK = 5,
            Threshold = 0,
            IncludeTrace = includeTrace,
            EnableQueryExpansion = enableExpansion
        };

    private static AiKnowledgeRetrievalRequest Request()
        => new(7, 100, 200, "问题", [KnowledgeId], new AiAgentKnowledgeConfig(Threshold: 0), 12_000);

    private sealed record PreviewSetup(AiKnowledgeRetriever Retriever, AiKnowledgePreviewer Previewer,
        IAiKnowledgeQueryExpander Expander, IEmbeddingClient Embedding);
}
