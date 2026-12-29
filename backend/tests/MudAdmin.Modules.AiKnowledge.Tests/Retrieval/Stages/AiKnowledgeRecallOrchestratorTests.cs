using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class AiKnowledgeRecallOrchestratorTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private const string Collection = "collection";

    [Fact]
    public async Task 混合检索开启但可见库均为纯向量模式时应标注关键词通道未启用()
    {
        var options = new AiRagOptions { HybridSearchEnabled = true };
        var plan = CreatePlan(options, keywordKnowledgeIds: []);
        var orchestrator = CreateOrchestrator(options);
        var trace = new RetrievalTraceCollector();

        var outcome = await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        Assert.Empty(outcome.KeywordMatches);
        var channel = Assert.Single(trace.Build().Channels, item => item.Channel == "keyword");
        Assert.Equal(0, channel.HitCount);
        Assert.Equal("可见知识库均为纯向量模式", channel.FallbackReason);
    }

    [Fact]
    public async Task 首轮为空应依次放宽阈值与纯向量兜底并带降级通道前缀()
    {
        var options = new AiRagOptions
        {
            HybridSearchEnabled = true,
            EmptyRetryEnabled = true,
            EmptyRetryThresholdFactor = 0.5,
            EmptyRetryTopKFactor = 2
        };
        var plan = CreatePlan(options, threshold: 0.9, topK: 5);
        var keywordSearch = Substitute.For<IAiKnowledgeKeywordSearch>();
        keywordSearch.ListKeywordChunksAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<int>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>?>(),
                Arg.Any<IRetrievalTraceSink?>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var store = Substitute.For<IVectorStore>();
        store.SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(), Arg.Any<AiVectorFilter>(),
                Arg.Any<CancellationToken>())
            .Returns([new AiVectorMatch("300", KnowledgeId, DocumentId, 300, 0.1)]);
        var orchestrator = CreateOrchestrator(options, keywordSearch, store);
        var trace = new RetrievalTraceCollector();

        var outcome = await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        Assert.Equal(1, outcome.Rankings.Sum(list => list.Count));
        var stages = trace.Build().Stages.Where(item => item.Stage == "degraded_retry").ToArray();
        Assert.Equal(2, stages.Length);
        Assert.Contains(stages, stage => stage.Note!.Contains("纯向量兜底", StringComparison.Ordinal));
        Assert.Contains(trace.Build().Channels, channel => channel.Channel.StartsWith("degraded_retry:", StringComparison.Ordinal));
        await store.Received(3).SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(),
            Arg.Any<AiVectorFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 阈值已为下限且候选数已达上限时应跳过无意义重试()
    {
        var options = new AiRagOptions
        {
            HybridSearchEnabled = true,
            EmptyRetryEnabled = true,
            EmptyRetryThresholdFactor = 1,
            EmptyRetryTopKFactor = 1
        };
        var plan = CreatePlan(options, threshold: 0, topK: options.MaxRetrievalCandidates);
        var keywordSearch = Substitute.For<IAiKnowledgeKeywordSearch>();
        keywordSearch.ListKeywordChunksAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<int>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>?>(),
                Arg.Any<IRetrievalTraceSink?>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var store = Substitute.For<IVectorStore>();
        store.SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(), Arg.Any<AiVectorFilter>(),
                Arg.Any<CancellationToken>())
            .Returns([]);
        var orchestrator = CreateOrchestrator(options, keywordSearch, store);
        var trace = new RetrievalTraceCollector();

        await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        var stage = Assert.Single(trace.Build().Stages, item => item.Stage == "degraded_retry");
        Assert.Equal("阈值已为下限且候选数已达上限，重试无意义", stage.Note);
        await store.Received(1).SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(),
            Arg.Any<AiVectorFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 关键词召回异常应降级为纯向量并记录回退原因()
    {
        var options = new AiRagOptions { HybridSearchEnabled = true };
        var plan = CreatePlan(options);
        var keywordSearch = Substitute.For<IAiKnowledgeKeywordSearch>();
        keywordSearch.ListKeywordChunksAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<int>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>?>(),
                Arg.Any<IRetrievalTraceSink?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AiKnowledgeKeywordChunk>>(
                new InvalidOperationException("fts broken")));
        var store = Substitute.For<IVectorStore>();
        store.SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(), Arg.Any<AiVectorFilter>(),
                Arg.Any<CancellationToken>())
            .Returns([]);
        var orchestrator = CreateOrchestrator(options, keywordSearch, store);
        var trace = new RetrievalTraceCollector();

        var outcome = await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        Assert.Empty(outcome.KeywordMatches);
        Assert.Contains(trace.Build().Channels,
            channel => channel.Channel == "keyword" && channel.FallbackReason == "关键词召回失败，已退化为纯向量检索");
    }

    [Fact]
    public async Task 向量召回应按粗排池取数并记录到追踪()
    {
        var options = new AiRagOptions { HybridSearchEnabled = false, EmptyRetryEnabled = false };
        var plan = CreatePlan(options, topK: 5);
        var store = Substitute.For<IVectorStore>();
        store.SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<int>(), Arg.Any<AiVectorFilter>(),
                Arg.Any<CancellationToken>())
            .Returns([new AiVectorMatch("300", KnowledgeId, DocumentId, 300, 0.9)]);
        var orchestrator = CreateOrchestrator(options, store: store);
        var trace = new RetrievalTraceCollector();

        await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        await store.Received(1).SearchAsync(Collection, Arg.Any<ReadOnlyMemory<float>>(), 512,
            Arg.Any<AiVectorFilter>(), Arg.Any<CancellationToken>());
        Assert.Equal(512, trace.Build().CoarseTopK);
    }

    [Fact]
    public async Task 关键词IDF应进入召回结果与追踪()
    {
        var options = new AiRagOptions { HybridSearchEnabled = true };
        var plan = CreatePlan(options);
        var keywordSearch = Substitute.For<IAiKnowledgeKeywordSearch>();
        keywordSearch.ListKeywordChunksAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<int>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>?>(),
                Arg.Any<IRetrievalTraceSink?>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeKeywordChunk(300, KnowledgeId, DocumentId, "问题说明")]);
        keywordSearch.GetTermStatisticsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns(new AiKeywordTermStatistics(4,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["问题"] = 1 }));
        var orchestrator = CreateOrchestrator(options, keywordSearch);
        var trace = new RetrievalTraceCollector();

        var outcome = await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        Assert.NotNull(outcome.KeywordTsim);
        Assert.True(outcome.KeywordTsim!.ContainsKey(300));
        Assert.InRange(outcome.KeywordTsim[300], 0d, 1d);
        Assert.NotNull(outcome.KeywordIdf);
        Assert.Contains(trace.Build().Stages, stage => stage.Stage == "keyword_idf");
    }

    [Fact]
    public async Task 关闭词项打分时不应产出tsim阶段()
    {
        var options = new AiRagOptions { HybridSearchEnabled = true };
        options.KeywordScoring.Enabled = false;
        var plan = CreatePlan(options);
        var keywordSearch = Substitute.For<IAiKnowledgeKeywordSearch>();
        keywordSearch.ListKeywordChunksAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<IReadOnlyCollection<string>>(),
                Arg.Any<int>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>?>(),
                Arg.Any<IRetrievalTraceSink?>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeKeywordChunk(300, KnowledgeId, DocumentId, "问题说明")]);
        var orchestrator = CreateOrchestrator(options, keywordSearch);
        var trace = new RetrievalTraceCollector();

        var outcome = await orchestrator.ExecuteAsync(plan, Embedding(), trace, CancellationToken.None);

        Assert.Null(outcome.KeywordTsim);
        Assert.DoesNotContain(trace.Build().Stages, stage => stage.Stage == "keyword_idf");
    }

    private static AiKnowledgeRecallOrchestrator CreateOrchestrator(AiRagOptions options,
        IAiKnowledgeKeywordSearch? keywordSearch = null, IVectorStore? store = null)
    {
        var search = keywordSearch ?? Substitute.For<IAiKnowledgeKeywordSearch>();
        var resolver = Substitute.For<IAiVectorStoreResolver>();
        resolver.ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>())
            .Returns(store ?? Substitute.For<IVectorStore>());
        var service = new AiKnowledgeRecallService(search, resolver, Options.Create(options),
            new AiKeywordScorer(Options.Create(options)), new AiKeywordQueryNormalizer(Options.Create(options)),
            NullLogger<AiKnowledgeRecallService>.Instance);
        return new AiKnowledgeRecallOrchestrator(service, Options.Create(options));
    }

    private static RetrievalPlan CreatePlan(AiRagOptions rag, IReadOnlyList<long>? keywordKnowledgeIds = null,
        double threshold = 0.2, int topK = 5)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(Threshold: threshold, TopK: topK), 12_000),
            Rag = rag,
            VisibleKnowledgeIds = [KnowledgeId],
            RetrievalSettings = new Dictionary<long, AiKnowledgeRetrievalSetting>
            {
                [KnowledgeId] = new(KnowledgeId, null, null)
            },
            WeightByKnowledge = new Dictionary<long, double> { [KnowledgeId] = 1d },
            KeywordKnowledgeIds = keywordKnowledgeIds ?? [KnowledgeId],
            Targets =
            [
                new AiKnowledgeRetrievalTarget(KnowledgeId, DocumentId, 1,
                    new AiVectorTargetSnapshot(400, KnowledgeId, DocumentId, 1, 1,
                        AiVectorStoreOptions.BuiltIn, Collection, 2, ModelKey))
            ],
            TopK = topK
        };

    private static QueryEmbeddingResult Embedding()
    {
        var model = new AiModelCatalogItem(1, ModelKey, ModelKey, AiModelTypes.Embedding, false, true, 60, 2);
        var vector = (ReadOnlyMemory<float>)new float[] { 1, 0 };
        return new QueryEmbeddingResult(
            new Dictionary<string, AiModelCatalogItem> { [ModelKey] = model },
            new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>> { [ModelKey] = [vector] },
            new Dictionary<string, ReadOnlyMemory<float>> { [ModelKey] = vector });
    }
}
