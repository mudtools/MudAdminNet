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
