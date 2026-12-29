using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class AiKnowledgeFusionProcessorTests
{
    private const long KnowledgeId = 100;

    [Fact]
    public void Knn第一段应输出精排候选全集且不受重排候选上限约束()
    {
        var rag = new AiRagOptions
        {
            FusionMode = AiRagOptions.FusionModeKnn,
            RerankEnabled = true,
            RerankCandidateLimit = 20,
            MaxRetrievalCandidates = 200
        };
        var plan = CreatePlan(rag, topK: 5);
        var matches = Enumerable.Range(1, 30).Select(Match).ToArray();

        var fused = AiKnowledgeFusionProcessor.Fuse(plan, Recall(matches), new RetrievalTraceCollector());

        Assert.Equal(30, fused.Count);
    }

    [Fact]
    public void 加权求和模式仍按重排候选上限截断()
    {
        var rag = new AiRagOptions { RerankEnabled = true, RerankCandidateLimit = 20 };
        var plan = CreatePlan(rag, topK: 5, rerankModelKey: "rerank");
        var matches = Enumerable.Range(1, 30).Select(Match).ToArray();

        var fused = AiKnowledgeFusionProcessor.Fuse(plan, Recall(matches), new RetrievalTraceCollector());

        Assert.Equal(20, fused.Count);
    }

    [Fact]
    public void Knn阶段应在追踪中记录融合模式()
    {
        var rag = new AiRagOptions { FusionMode = AiRagOptions.FusionModeKnn };
        var plan = CreatePlan(rag);
        var trace = new RetrievalTraceCollector();

        AiKnowledgeFusionProcessor.Fuse(plan, Recall([Match(1)]), trace);

        var stage = Assert.Single(trace.Build().Stages);
        Assert.Equal("fusion", stage.Stage);
        Assert.Equal(AiRagOptions.FusionModeKnn, stage.Note);
    }

    private static AiVectorMatch Match(int index)
        => new($"c{index}", KnowledgeId, 1, index, 1d / index);

    private static RecallOutcome Recall(IReadOnlyList<AiVectorMatch> matches)
        => new([matches], [], new Dictionary<long, double>(), new Dictionary<long, double>());

    private static RetrievalPlan CreatePlan(AiRagOptions rag, int topK = 5, string? rerankModelKey = null)
        => new()
        {
            Request = new AiKnowledgeRetrievalRequest(7, 100, 200, "问题", [KnowledgeId],
                new AiAgentKnowledgeConfig(RerankModelKey: rerankModelKey), 24_000),
            Rag = rag,
            VisibleKnowledgeIds = [KnowledgeId],
            RetrievalSettings = new Dictionary<long, AiKnowledgeRetrievalSetting>
            {
                [KnowledgeId] = new(KnowledgeId, null, null)
            },
            WeightByKnowledge = new Dictionary<long, double> { [KnowledgeId] = 0.3 },
            KeywordKnowledgeIds = [KnowledgeId],
            Targets = [],
            TopK = topK
        };
}
