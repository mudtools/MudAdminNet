using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class AiKnowledgeKnnRefinerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";

    [Fact]
    public async Task 应按精确余弦与词项分融合并把召回顺序靠后的候选提前()
    {
        var plan = CreatePlan(new AiRagOptions());
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>
            {
                [900] = new float[] { 1, 0 },
                [901] = new float[] { 0, 1 }
            });
        var refiner = new AiKnowledgeKnnRefiner(readStore);
        var trace = new RetrievalTraceCollector();
        // 第一段 901 融合分更高，但第二段精确余弦更支持 900。
        var candidates = new[]
        {
            new CitationCandidate(Row(900, "乙"), 0.2),
            new CitationCandidate(Row(901, "甲"), 0.9)
        };

        var refined = await refiner.RefineAsync(
            new RetrievalRun(plan, Embedding(), Recall(), trace, CancellationToken.None), candidates,
            CancellationToken.None);

        Assert.Equal([900L, 901L], refined.Select(item => item.Row.ChunkId));
        Assert.Equal(0.3, refined[0].Score, 6);
        Assert.Equal(0.7 * (1d / 6d), refined[1].Score, 6);
    }

    [Fact]
    public async Task 纯向量库的第二段应只使用精确余弦()
    {
        var rag = new AiRagOptions { VectorSimilarityWeight = 1 };
        var plan = CreatePlan(rag, weight: 1);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>> { [900] = new float[] { 1, 0 } });
        var refiner = new AiKnowledgeKnnRefiner(readStore);

        var refined = await refiner.RefineAsync(
            new RetrievalRun(plan, Embedding(), Recall(), new RetrievalTraceCollector(), CancellationToken.None),
            [new CitationCandidate(Row(900, "甲"), 0.1)], CancellationToken.None);

        Assert.Single(refined);
        Assert.Equal(1d, refined[0].Score, 6);
    }

    [Fact]
    public async Task 缺少本地向量时应回退召回原始分并记录阶段说明()
    {
        var plan = CreatePlan(new AiRagOptions());
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>());
        var refiner = new AiKnowledgeKnnRefiner(readStore);
        var trace = new RetrievalTraceCollector();
        var recall = new RecallOutcome([], [],
            new Dictionary<long, double> { [900] = 0.9, [901] = 0.8 },
            new Dictionary<long, double>());
        var candidates = new[]
        {
            new CitationCandidate(Row(900, "乙"), 0.2),
            new CitationCandidate(Row(901, "乙"), 0.9)
        };

        var refined = await refiner.RefineAsync(
            new RetrievalRun(plan, Embedding(), recall, trace, CancellationToken.None), candidates,
            CancellationToken.None);

        Assert.Equal([900L, 901L], refined.Select(item => item.Row.ChunkId));
        Assert.Contains(trace.Build().Stages,
            stage => stage.Stage == "knn_fusion" && stage.Note!.Contains("回退", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 应记录第二段ID数与词项相似度明细()
    {
        var plan = CreatePlan(new AiRagOptions());
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>
            {
                [900] = new float[] { 1, 0 },
                [901] = new float[] { 1, 0 }
            });
        var refiner = new AiKnowledgeKnnRefiner(readStore);
        var trace = new RetrievalTraceCollector();

        await refiner.RefineAsync(
            new RetrievalRun(plan, Embedding(), Recall(), trace, CancellationToken.None),
            [new CitationCandidate(Row(900, "甲"), 0.5), new CitationCandidate(Row(901, "乙"), 0.4)],
            CancellationToken.None);

        var built = trace.Build();
        Assert.Equal(2, built.KnnSecondPassIds);
        Assert.Equal(1d / 6d, built.TermSimilarities!["900"], 6);
        Assert.Equal(0d, built.TermSimilarities["901"], 6);
    }

    private static AiKnowledgeCitationRow Row(long chunkId, string content)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, content, "文件.txt", "DOC-1", "知识库",
            content.Length, 0, content.Length, null, null, null);

    private static QueryEmbeddingResult Embedding()
    {
        var vector = (ReadOnlyMemory<float>)new float[] { 1, 0 };
        return new QueryEmbeddingResult(
            new Dictionary<string, AiModelCatalogItem>(),
            new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>> { [ModelKey] = [vector] },
            new Dictionary<string, ReadOnlyMemory<float>> { [ModelKey] = vector });
    }

    private static RecallOutcome Recall()
        => new([], [], new Dictionary<long, double>(), new Dictionary<long, double>());

    private static RetrievalPlan CreatePlan(AiRagOptions rag, double weight = 0.3)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "甲", [KnowledgeId],
                new AiAgentKnowledgeConfig(), 24_000),
            Rag = rag,
            VisibleKnowledgeIds = [KnowledgeId],
            RetrievalSettings = new Dictionary<long, AiKnowledgeRetrievalSetting>
            {
                [KnowledgeId] = new(KnowledgeId, null, null)
            },
            WeightByKnowledge = new Dictionary<long, double> { [KnowledgeId] = weight },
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
