using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>融合纯计算：加权求和默认，RRF 可选；复用既有算法 helper，不保存状态。</summary>
public static class AiKnowledgeFusionProcessor
{
    public static IReadOnlyList<AiVectorMatch> Fuse(RetrievalPlan plan, RecallOutcome recall,
        IRetrievalTraceSink trace)
    {
        var (_, rerankKey, _) = RetrievalRerankPolicy.Resolve(plan.Rag, plan.Request.Config);
        var candidateLimit = RetrievalRerankPolicy.CandidateLimit(plan.TopK, rerankKey, plan.Rag);
        var fusionMode = AiRagOptions.NormalizeFusionMode(plan.Rag.FusionMode);
        IReadOnlyList<AiVectorMatch> best;
        if (fusionMode == AiRagOptions.FusionModeRrf)
        {
            var allRankings = new List<IReadOnlyList<AiVectorMatch>>(recall.Rankings);
            if (recall.KeywordMatches.Count > 0)
            {
                allRankings.Add(recall.KeywordMatches);
            }
            best = AiVectorRrf.Fuse(allRankings, candidateLimit);
        }
        else
        {
            best = AiVectorWeightedFusion.Fuse(recall.KeywordMatches, recall.Rankings, plan.WeightByKnowledge,
                candidateLimit);
        }
        AiKnowledgeMetrics.FusedCount.Add(best.Count);
        trace.AddStage("fusion", recall.Rankings.Sum(a => a.Count) + recall.KeywordMatches.Count, best.Count,
            fusionMode);
        return best;
    }
}
