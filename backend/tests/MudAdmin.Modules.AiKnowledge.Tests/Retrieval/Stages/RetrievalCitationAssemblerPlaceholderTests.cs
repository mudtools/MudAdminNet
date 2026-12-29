using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

/// <summary>
/// 引用装配中的占位块行为：<c>filter_empty</c> 入口剔除、排序降权、占比护栏，
/// 且占位来源在 trace 中可区分（复用块级 <c>SemanticSource</c>）。
/// </summary>
public sealed class RetrievalCitationAssemblerPlaceholderTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;

    [Fact]
    public async Task filter_empty开启时应剔除纯向量占位块并降权保留项()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeCitationRow>>(new[]
            {
                Row(900),
                PlaceholderRow(901),
                PlaceholderRow(902),
                Row(903),
                Row(904),
                Row(905)
            }));
        var assembler = new RetrievalCitationAssembler(readStore,
            Options.Create(new AiRagOptions { FilterEmptyPlaceholderChunks = true }));
        var trace = new RecordingTraceSink();
        var best = new[]
        {
            Match(900),
            Match(901),
            Match(902, score: 1.0, source: "keyword_keyword"),
            Match(903),
            Match(904),
            Match(905)
        };

        var candidates = await assembler.ResolveCandidatesAsync(best, trace, CancellationToken.None);

        // 纯向量占位块 901 被剔除；关键词命中与其余正文块保留，占位块降到 1/5（不超过两成）。
        Assert.Equal([900L, 902L, 903L, 904L, 905L], candidates.Select(a => a.Row.ChunkId));
        Assert.Equal(0.8, candidates.Single(a => a.Row.ChunkId == 902).Score);
        Assert.Contains(trace.Stages, stage => stage.Name == "placeholder_filter"
            && stage.Note!.Contains("filter_empty"));
        Assert.Contains(trace.Stages, stage => stage.Name == "placeholder_weight"
            && stage.Note!.Contains("降权"));
    }

    [Fact]
    public async Task 占比护栏应把占位块收敛到两成以内()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeCitationRow>>(new[]
            {
                PlaceholderRow(900),
                PlaceholderRow(901),
                PlaceholderRow(902),
                PlaceholderRow(903),
                Row(904),
                Row(905),
                Row(906),
                Row(907)
            }));
        var assembler = new RetrievalCitationAssembler(readStore, Options.Create(new AiRagOptions()));
        var trace = new RecordingTraceSink();
        var best = new[]
        {
            Match(900, score: 0.95, source: "keyword_content"),
            Match(901, score: 0.9, source: "keyword_content"),
            Match(902, score: 0.85, source: "keyword_content"),
            Match(903, score: 0.8, source: "keyword_content"),
            Match(904, score: 0.75),
            Match(905, score: 0.7),
            Match(906, score: 0.65),
            Match(907, score: 0.6)
        };

        var candidates = await assembler.ResolveCandidatesAsync(best, trace, CancellationToken.None);

        var placeholders = candidates.Count(a => AiKnowledgePlaceholderPolicy.IsPlaceholder(a.Row));
        Assert.True(placeholders * 1d / candidates.Length <= AiKnowledgePlaceholderPolicy.MaxShare);
        Assert.Contains(trace.Stages, stage => stage.Name == "placeholder_cap"
            && stage.Note!.Contains("占比护栏"));
    }

    [Fact]
    public async Task 装配轨迹应展示被跳过占位块的语义来源()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var assembler = new RetrievalCitationAssembler(readStore, Options.Create(new AiRagOptions()));
        var trace = new RecordingTraceSink();
        var plan = CreatePlan();
        var ordered = new[]
        {
            new CitationCandidate(Row(900), 0.9),
            new CitationCandidate(PlaceholderRow(901), 0.8)
        };

        var result = await assembler.AssembleAsync(plan, ordered, trace, CancellationToken.None);

        var skipped = Assert.Single(trace.Stages, stage => stage.Name == "citation_empty_content");
        Assert.Contains("region_description×1", skipped.Note!);
        var citation = Assert.Single(result.Citations);
        Assert.Equal(900, citation.ChunkId);
    }

    private static RetrievalPlan CreatePlan()
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, KnowledgeId, DocumentId, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(), MaxContextChars: 100_000),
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
                new AiKnowledgeRetrievalTarget(KnowledgeId, DocumentId, 1,
                    new AiVectorTargetSnapshot(400, KnowledgeId, DocumentId, 1, 1,
                        AiVectorStoreOptions.BuiltIn, "collection", 2, "embedding"))
            ],
            TopK = 5
        };

    private static AiKnowledgeCitationRow Row(long chunkId)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, $"内容{chunkId}", "文件.txt", "DOC-1", "知识库",
            2, 0, 10, null, null, null);

    private static AiKnowledgeCitationRow PlaceholderRow(long chunkId)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, "", "文件.txt", "DOC-1", "知识库",
            0, 0, 0, null, null, null, SemanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription);

    private static AiVectorMatch Match(long chunkId, double score = 0.5, string? source = null)
        => new($"id-{chunkId}", KnowledgeId, DocumentId, chunkId, score, source);

    private sealed record TraceStage(string Name, int Before, int After, string? Note);

    private sealed class RecordingTraceSink : IRetrievalTraceSink
    {
        public List<TraceStage> Stages { get; } = [];

        public void AddChannel(string channel, int hitCount, string? fallbackReason = null)
        {
        }

        public void AddStage(string stage, int before, int after, string? note = null)
            => Stages.Add(new TraceStage(stage, before, after, note));
    }
}
