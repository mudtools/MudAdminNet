using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class AiKnowledgePostRetrievalPipelineTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";

    [Fact]
    public async Task 重排失败应降级为融合原顺序()
    {
        var rag = new AiRagOptions { RerankEnabled = true };
        var plan = CreatePlan(rag, rerankModelKey: "rerank");
        var rerank = Substitute.For<IRerankClient>();
        rerank.RerankAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<int>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiRerankResult>(new InvalidOperationException("rerank down")));
        var pipeline = CreatePipeline(rag, rerank);
        var candidates = Candidates((900, 0.8), (901, 0.5));
        var trace = new RetrievalTraceCollector();

        var ordered = await pipeline.ProcessAsync(Run(plan, Embedding(), trace), candidates, null,
            CancellationToken.None);

        Assert.Equal([900L, 901L], ordered.Select(item => item.Row.ChunkId));
        Assert.Equal([0.8, 0.5], ordered.Select(item => item.Score));
    }

    [Fact]
    public async Task 上下文预算应早于中间丢失重排且阶段按顺序记录()
    {
        var rag = new AiRagOptions
        {
            RerankEnabled = false,
            EnableRedundancyFilter = false,
            EnableMmr = false,
            MaxContextTokens = 2,
            EnableLostInMiddle = true
        };
        var plan = CreatePlan(rag);
        var pipeline = CreatePipeline(rag);
        var candidates = new[]
        {
            new CitationCandidate(Row(900, tokenCount: 2), 0.9),
            new CitationCandidate(Row(901, tokenCount: 2), 0.8),
            new CitationCandidate(Row(902, tokenCount: 2), 0.7)
        };
        var trace = new RetrievalTraceCollector();

        var ordered = await pipeline.ProcessAsync(Run(plan, Embedding(), trace), candidates, null,
            CancellationToken.None);

        var kept = Assert.Single(ordered);
        Assert.Equal(900, kept.Row.ChunkId);
        var stages = trace.Build().Stages.Select(stage => stage.Stage).ToArray();
        Assert.True(Array.IndexOf(stages, "budget") < Array.IndexOf(stages, "lostInMiddle"));
    }

    [Fact]
    public async Task 多Embedding模型混用时应跳过MMR并记录原因()
    {
        var rag = new AiRagOptions
        {
            RerankEnabled = false,
            EnableRedundancyFilter = false,
            EnableMmr = true,
            MaxContextTokens = 0,
            EnableLostInMiddle = false
        };
        var plan = CreatePlan(rag);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>());
        var pipeline = new AiKnowledgePostRetrievalPipeline(readStore, Substitute.For<IRerankClient>(),
            Options.Create(rag), NullLogger<AiKnowledgePostRetrievalPipeline>.Instance);
        var embedding = new QueryEmbeddingResult(
            new Dictionary<string, AiModelCatalogItem>(),
            new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>>(),
            new Dictionary<string, ReadOnlyMemory<float>>
            {
                ["model-a"] = new float[] { 1, 0 },
                ["model-b"] = new float[] { 0, 1 }
            });
        var trace = new RetrievalTraceCollector();

        var ordered = await pipeline.ProcessAsync(
            new RetrievalRun(plan, embedding, Recall(), trace, CancellationToken.None),
            Candidates((900, 0.8), (901, 0.5)), null, CancellationToken.None);

        Assert.Equal(2, ordered.Count);
        Assert.Contains(trace.Build().Stages,
            stage => stage.Stage == "mmr" && stage.Note == "多 Embedding 模型混用，已跳过");
    }

    [Fact]
    public async Task RankFeature应按块重要度加分并记录阶段()
    {
        var rag = new AiRagOptions { RerankEnabled = false };
        var plan = CreatePlan(rag, rankFeatureEnabled: true, metadataSchemaJson: """[{"key":"dept"}]""");
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListDocumentMetadataAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var pipeline = new AiKnowledgePostRetrievalPipeline(readStore, Substitute.For<IRerankClient>(),
            Options.Create(rag), NullLogger<AiKnowledgePostRetrievalPipeline>.Instance);
        var first = Row(900, page: 1, heading: "第一章");
        var second = Row(901);
        var trace = new RetrievalTraceCollector();

        var ordered = await pipeline.ProcessAsync(Run(plan, Embedding(), trace),
            [new CitationCandidate(first, 0.5), new CitationCandidate(second, 0.5)], null, CancellationToken.None);

        Assert.Equal(900, ordered[0].Row.ChunkId);
        Assert.Equal(0.5 + rag.RankFeature.FirstPageWeight + rag.RankFeature.HeadingWeight, ordered[0].Score, 6);
        Assert.Contains(trace.Build().Stages, stage => stage.Stage == "rank_feature");
    }

    private static AiKnowledgePostRetrievalPipeline CreatePipeline(AiRagOptions rag, IRerankClient? rerank = null)
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>());
        return new AiKnowledgePostRetrievalPipeline(readStore, rerank ?? Substitute.For<IRerankClient>(),
            Options.Create(rag), NullLogger<AiKnowledgePostRetrievalPipeline>.Instance);
    }

    private static CitationCandidate[] Candidates(params (long ChunkId, double Score)[] items)
        => items.Select(item => new CitationCandidate(Row(item.ChunkId), item.Score)).ToArray();

    private static AiKnowledgeCitationRow Row(long chunkId, int tokenCount = 2, int? page = null,
        string? heading = null)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, $"内容{chunkId}", "文件.txt", "DOC-1", "知识库",
            tokenCount, 0, 10, heading, page, null);

    private static QueryEmbeddingResult Embedding()
    {
        var vector = (ReadOnlyMemory<float>)new float[] { 1, 0 };
        return new QueryEmbeddingResult(
            new Dictionary<string, AiModelCatalogItem>(),
            new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>>
            {
                [ModelKey] = [vector]
            },
            new Dictionary<string, ReadOnlyMemory<float>> { [ModelKey] = vector });
    }

    private static RecallOutcome Recall()
        => new([], [], new Dictionary<long, double>(), new Dictionary<long, double>());

    private static RetrievalRun Run(RetrievalPlan plan, QueryEmbeddingResult embedding, IRetrievalTraceSink trace)
        => new(plan, embedding, Recall(), trace, CancellationToken.None);

    private static RetrievalPlan CreatePlan(AiRagOptions rag, string? rerankModelKey = null,
        bool rankFeatureEnabled = false, string? metadataSchemaJson = null)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(RerankModelKey: rerankModelKey), 24_000),
            Rag = rag,
            VisibleKnowledgeIds = [KnowledgeId],
            RetrievalSettings = new Dictionary<long, AiKnowledgeRetrievalSetting>
            {
                [KnowledgeId] = new(KnowledgeId, null, null, rankFeatureEnabled, metadataSchemaJson)
            },
            WeightByKnowledge = new Dictionary<long, double> { [KnowledgeId] = 0.3 },
            KeywordKnowledgeIds = [KnowledgeId],
            Targets =
            [
                new AiKnowledgeRetrievalTarget(KnowledgeId, DocumentId, 1,
                    new AiVectorTargetSnapshot(400, KnowledgeId, DocumentId, 1, 1,
                        AiVectorStoreOptions.BuiltIn, "collection", 2, ModelKey))
            ],
            TopK = 5
        };
}
