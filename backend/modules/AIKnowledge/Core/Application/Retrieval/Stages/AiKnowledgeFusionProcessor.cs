using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

/// <summary>融合纯计算：加权求和默认，RRF 可选，Knn 走两段式的第一段；复用既有算法 helper，不保存状态。</summary>
public static class AiKnowledgeFusionProcessor
{
    public static IReadOnlyList<AiVectorMatch> Fuse(RetrievalPlan plan, RecallOutcome recall,
        IRetrievalTraceSink trace)
    {
        var (_, rerankKey, _) = RetrievalRerankPolicy.Resolve(plan.Rag, plan.Request.Config);
        var fusionMode = AiRagOptions.NormalizeFusionMode(plan.Rag.FusionMode);
        // Knn 第一段输出的是“精排候选”全集（粗排池内按文本+向量融合分排序），第二段再按 ID 精确余弦重排。
        var candidateLimit = fusionMode == AiRagOptions.FusionModeKnn
            ? Math.Clamp(plan.Rag.MaxRetrievalCandidates, plan.TopK, plan.Rag.MaxRetrievalCandidates)
            : RetrievalRerankPolicy.CandidateLimit(plan.TopK, rerankKey, plan.Rag);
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
