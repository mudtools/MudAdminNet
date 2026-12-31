using Microsoft.Extensions.Logging.Abstractions;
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
/// 引用装配预算测试：请求级 token 预算优先于全局选项（graph 检索节点按 显式放大），
/// 保证注入上下文的裁剪口径与节点声明一致。
/// </summary>
public sealed class RetrievalCitationAssemblerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;

    [Fact]
    public async Task 请求级token预算应按声明裁剪且不影响字符预算()
    {
        var assembler = CreateAssembler(new AiRagOptions { CitationContextTokenBudget = 100 });
        var plan = CreatePlan(CitationTokenBudget: 5, MaxContextChars: 100_000);
        var candidates = new[]
        {
            new CitationCandidate(Row(900, tokenCount: 3), 0.9),
            new CitationCandidate(Row(901, tokenCount: 3), 0.8)
        };

        var result = await assembler.AssembleAsync(plan, candidates, NoOpRetrievalTraceSink.Instance,
            CancellationToken.None);

        var kept = Assert.Single(result.Citations);
        Assert.Equal(900, kept.ChunkId);
    }

    [Fact]
    public async Task 未声明请求级预算应回落全局选项()
    {
        var assembler = CreateAssembler(new AiRagOptions { CitationContextTokenBudget = 5 });
        var plan = CreatePlan(CitationTokenBudget: null, MaxContextChars: 100_000);
        var candidates = new[]
        {
            new CitationCandidate(Row(900, tokenCount: 3), 0.9),
            new CitationCandidate(Row(901, tokenCount: 3), 0.8)
        };

        var result = await assembler.AssembleAsync(plan, candidates, NoOpRetrievalTraceSink.Instance,
            CancellationToken.None);

        var kept = Assert.Single(result.Citations);
        Assert.Equal(900, kept.ChunkId);
    }

    [Fact]
    public async Task 请求级预算为零应视为不限制()
    {
        var assembler = CreateAssembler(new AiRagOptions { CitationContextTokenBudget = 5 });
        var plan = CreatePlan(CitationTokenBudget: 0, MaxContextChars: 100_000);
        var candidates = new[]
        {
            new CitationCandidate(Row(900, tokenCount: 3), 0.9),
            new CitationCandidate(Row(901, tokenCount: 3), 0.8)
        };

        var result = await assembler.AssembleAsync(plan, candidates, NoOpRetrievalTraceSink.Instance,
            CancellationToken.None);

        Assert.Equal(2, result.Citations.Count);
    }

    [Fact]
    public async Task 父子提升后应按父块token计量预算而非子块()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListParentContentsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<(long DocumentId, string ParentKey), ParentChunkContext>
            {
                [(DocumentId, "p1")] = new ParentChunkContext(9001, "很长的父块正文" + new string('长', 100), 600),
                [(DocumentId, "p2")] = new ParentChunkContext(9002, "另一段很长的父块正文" + new string('长', 100), 600)
            });
        var assembler = new RetrievalCitationAssembler(readStore,
            Options.Create(new AiRagOptions { CitationContextTokenBudget = 500 }));
        var plan = CreatePlan(CitationTokenBudget: null, MaxContextChars: 100_000);
        var candidates = new[]
        {
            new CitationCandidate(RowWithParent(900, tokenCount: 2, "p1"), 0.9),
            new CitationCandidate(RowWithParent(901, tokenCount: 2, "p2"), 0.8),
            new CitationCandidate(RowWithParent(902, tokenCount: 2, "p2"), 0.7)
        };

        var trace = new ListRetrievalTraceSink();
        var result = await assembler.AssembleAsync(plan, candidates, trace, CancellationToken.None);

        // 子块各 2 token、父块各 600 token：按父块计量时第 2 条必然超预算，绝不因子块小而放过。
        var kept = Assert.Single(result.Citations);
        Assert.Equal(900, kept.ChunkId);
        Assert.Contains(trace.Stages, stage => stage.Stage == "context" && stage.Note != null
                                               && stage.Note.StartsWith("token预算裁剪", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 首条父块自身超预算时保底保留一条并留痕()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListParentContentsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<(long DocumentId, string ParentKey), ParentChunkContext>
            {
                [(DocumentId, "p1")] = new ParentChunkContext(9001, new string('长', 200), 800)
            });
        var assembler = new RetrievalCitationAssembler(readStore,
            Options.Create(new AiRagOptions { CitationContextTokenBudget = 100 }));
        var plan = CreatePlan(CitationTokenBudget: null, MaxContextChars: 100_000);

        var trace = new ListRetrievalTraceSink();
        var result = await assembler.AssembleAsync(plan,
            new[] { new CitationCandidate(RowWithParent(900, tokenCount: 1, "p1"), 0.9) }, trace,
            CancellationToken.None);

        var kept = Assert.Single(result.Citations);
        Assert.Equal(900, kept.ChunkId);
        Assert.Contains(trace.Stages, stage => stage.Stage == "context" && stage.Note != null
                                               && stage.Note.Contains("保底策略", StringComparison.Ordinal));
    }

    private static AiKnowledgeCitationRow RowWithParent(long chunkId, int tokenCount, string parentKey)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, $"内容{chunkId}", "文件.txt", "DOC-1", "知识库",
            tokenCount, 0, 10, null, null, parentKey);

    private sealed class ListRetrievalTraceSink : IRetrievalTraceSink
    {
        public List<(string Stage, int Before, int After, string? Note)> Stages { get; } = [];

        public void AddChannel(string channel, int hitCount, string? fallbackReason = null)
        {
        }

        public void AddStage(string stage, int before, int after, string? note)
            => Stages.Add((stage, before, after, note));
    }

    private static RetrievalCitationAssembler CreateAssembler(AiRagOptions rag)
        => new(Substitute.For<IAiKnowledgeRetrievalReadStore>(), Options.Create(rag));

    private static RetrievalPlan CreatePlan(int? CitationTokenBudget, int MaxContextChars)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(), MaxContextChars: MaxContextChars,
                CitationTokenBudget: CitationTokenBudget),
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

    private static AiKnowledgeCitationRow Row(long chunkId, int tokenCount = 2, int? page = null,
        string? heading = null)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, $"内容{chunkId}", "文件.txt", "DOC-1", "知识库",
            tokenCount, 0, 10, heading, page, null);
}
