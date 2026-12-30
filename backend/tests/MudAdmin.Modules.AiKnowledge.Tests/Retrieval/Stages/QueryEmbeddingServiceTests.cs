using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class QueryEmbeddingServiceTests
{
    private const long KnowledgeId = 100;
    private const string ModelKey = "embedding";
    private static readonly string[] VariantOnlyTexts = ["变体"];

    [Fact]
    public async Task 无扩展器时应直接返回空且不读取库设置()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var service = CreateService(readStore);

        var variants = await service.ExpandPreviewQueriesAsync([KnowledgeId], "问题", 7, CancellationToken.None);

        Assert.Null(variants);
        await readStore.DidNotReceive().ListQueryExpansionSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 库级查询扩展启用时应携带首个显式模型与真实用户调用扩展器()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListQueryExpansionSettingsAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(KnowledgeId)),
                Arg.Any<CancellationToken>())
            .Returns([
                new AiKnowledgeQueryExpansionSetting(KnowledgeId, true, null),
                new AiKnowledgeQueryExpansionSetting(101, true, "chat-model")
            ]);
        var expander = Substitute.For<IAiKnowledgeQueryExpander>();
        expander.ExpandAsync("问题", "chat-model", 9, 0, Arg.Any<CancellationToken>())
            .Returns(["变体一", "变体二"]);
        var service = CreateService(readStore, expander);

        var variants = await service.ExpandPreviewQueriesAsync([KnowledgeId, 101], "问题", 9,
            CancellationToken.None);

        Assert.Equal(["变体一", "变体二"], variants);
        await expander.Received(1).ExpandAsync("问题", "chat-model", 9, 0, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 库级查询扩展全部关闭时应返回空且不调用扩展器()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListQueryExpansionSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeQueryExpansionSetting(KnowledgeId, false, "chat-model")]);
        var expander = Substitute.For<IAiKnowledgeQueryExpander>();
        var service = CreateService(readStore, expander);

        var variants = await service.ExpandPreviewQueriesAsync([KnowledgeId], "问题", 9, CancellationToken.None);

        Assert.Null(variants);
        await expander.DidNotReceive().ExpandAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 查询构造应保留原问题并去除重复空白变体()
    {
        using var plan = CreatePlan([" 变体 ", "变体", "另一变体", "", "问题"]);

        var queries = QueryEmbeddingService.BuildQueries(plan);

        Assert.Equal(["问题", "变体", "另一变体"], queries);
    }

    [Fact]
    public async Task 模型缺失或停用应拒绝查询向量化()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var service = CreateService(readStore, models: models);

        using var plan = CreatePlan();
        var missing = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            service.EmbedAsync(plan, ["问题"], CancellationToken.None));
        Assert.Contains("不可用", missing.Message);

        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, false, 60, 2)]);
        var disabled = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            service.EmbedAsync(plan, ["问题"], CancellationToken.None));
        Assert.Contains("不可用", disabled.Message);
    }

    [Fact]
    public async Task 查询向量应命中缓存并只向量化未命中项且写回结果()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(keys =>
                keys.SequenceEqual(new[]
                {
                    EmbeddingCacheKeyFactory.Key(ModelKey, null, "问题"),
                    EmbeddingCacheKeyFactory.Key(ModelKey, null, "变体")
                })), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, CachedEmbedding>>(
                new Dictionary<string, CachedEmbedding>
                {
                    [EmbeddingCacheKeyFactory.Key(ModelKey, null, "问题")] =
                        new CachedEmbedding(new float[] { 1, 0 }, null, false)
                }));
        var client = Substitute.For<IEmbeddingClient>();
        client.EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(texts => texts.SequenceEqual(VariantOnlyTexts)),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 2, [new ReadOnlyMemory<float>(new float[] { 0, 1 })]));
        var service = CreateService(readStore, models: models, client: client, cache: cache);

        using var plan = CreatePlan(["变体"]);
        var result = await service.EmbedAsync(plan, ["问题", "变体"], CancellationToken.None);

        Assert.Equal(new float[] { 1, 0 }, result.QueryVectors[ModelKey].ToArray());
        Assert.Equal(new float[] { 0, 1 }, result.EmbeddedByModel[ModelKey][1].ToArray());
        await cache.Received(1).SetManyAsync(ModelKey,
            Arg.Is<IReadOnlyDictionary<string, CachedEmbedding>>(map =>
                map.Count == 1 && map.ContainsKey(EmbeddingCacheKeyFactory.Key(ModelKey, null, "变体"))),
            Arg.Any<CancellationToken>());
        await client.DidNotReceive().EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(texts =>
            texts.Contains("问题")), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌入返回维度不符应拒绝()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var models = Substitute.For<IAiModelCatalog>();
        models.ListAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2)]);
        var client = Substitute.For<IEmbeddingClient>();
        client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 2, [new ReadOnlyMemory<float>(new float[] { 1, 0, 0 })]));
        var service = CreateService(readStore, models: models, client: client);
        using var plan = CreatePlan();

        var exception = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            service.EmbedAsync(plan, ["问题"], CancellationToken.None));

        Assert.Contains("维度", exception.Message);
    }

    private static QueryEmbeddingService CreateService(IAiKnowledgeRetrievalReadStore readStore,
        IAiKnowledgeQueryExpander? expander = null, IAiModelCatalog? models = null,
        IEmbeddingClient? client = null, IEmbeddingCache? cache = null)
        => new(readStore, models ?? Substitute.For<IAiModelCatalog>(),
            client ?? Substitute.For<IEmbeddingClient>(),
            expander is null ? [] : [expander], cache is null ? [] : [cache],
            NullLogger<QueryEmbeddingService>.Instance);

    private static RetrievalPlan CreatePlan(IReadOnlyList<string>? alternativeQueries = null)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(),
                MaxContextChars: 12_000,
                AlternativeQueries: alternativeQueries),
            Rag = new AiRagOptions(),
            VisibleKnowledgeIds = [KnowledgeId],
            RetrievalSettings = new Dictionary<long, AiKnowledgeRetrievalSetting>
            {
                [KnowledgeId] = new(KnowledgeId, null, null)
            },
            WeightByKnowledge = new Dictionary<long, double> { [KnowledgeId] = 0.3 },
            KeywordKnowledgeIds = [KnowledgeId],
            Targets =
            [
                new AiKnowledgeRetrievalTarget(KnowledgeId, 200, 1,
                    new AiVectorTargetSnapshot(400, KnowledgeId, 200, 1, 1,
                        AiVectorStoreOptions.BuiltIn, "collection", 2, ModelKey))
            ],
            TopK = 5
        };
}
