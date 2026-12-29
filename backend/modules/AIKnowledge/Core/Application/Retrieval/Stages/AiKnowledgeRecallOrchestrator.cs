using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

public sealed class AiKnowledgeRecallOrchestrator(
    AiKnowledgeRecallService recallService,
    IOptions<AiRagOptions> ragOptions)
{
    private const string RetryChannelPrefix = "degraded_retry:";

    public async Task<RecallOutcome> ExecuteAsync(RetrievalPlan plan, QueryEmbeddingResult embedding,
        IRetrievalTraceSink trace, CancellationToken timeoutToken)
    {
        var rag = ragOptions.Value;
        var rankings = new List<IReadOnlyList<AiVectorMatch>>();
        var keywordMatches = new List<AiVectorMatch>();
        var keywordLimit = Math.Clamp(rag.HybridSearchCandidateLimit, 1, rag.MaxRetrievalCandidates);
        // 粗排池：向量召回先取到 CoarseTopK，融合与精排再从中选；启动校验保证它不小于用户 TopK 上限。
        var coarseTopK = Math.Max(plan.TopK, rag.CoarseTopK);
        trace.SetCoarsePoolSize(coarseTopK);
        var keywordEnabled = rag.HybridSearchEnabled && plan.KeywordKnowledgeIds.Count > 0;
        var vectorDebugScores = new Dictionary<long, double>();
        var termDebugScores = new Dictionary<long, double>();
        var keywordTsim = new Dictionary<long, double>();
        var keywordIdf = new Dictionary<long, IReadOnlyList<AiKeywordTermScore>>();

        async Task RecallKeywordsAsync(int limit, string channelPrefix = "")
        {
            if (!keywordEnabled)
            {
                return;
            }
            var result = await recallService.RecallByKeywordAsync(plan.KeywordKnowledgeIds, plan.Request.Question,
                trace, timeoutToken, plan.AllowedDocumentIds, limit, channelPrefix);
            if (result.Matches.Count > 0)
            {
                AiKnowledgeMetrics.KeywordRecallCount.Add(result.Matches.Count);
                keywordMatches.AddRange(result.Matches);
            }
            foreach (var pair in result.KeywordTsim)
            {
                keywordTsim[pair.Key] = pair.Value;
            }
            foreach (var pair in result.KeywordIdf)
            {
                keywordIdf[pair.Key] = pair.Value;
            }
        }

        await recallService.SearchVectorsAsync(plan, embedding, plan.Request.Config.Threshold, coarseTopK,
            rankings, trace, string.Empty, timeoutToken);
        if (keywordEnabled)
        {
            await RecallKeywordsAsync(keywordLimit);
        }
        else
        {
            trace.AddChannel(RetrievalTraceCollector.KeywordChannel, 0,
                rag.HybridSearchEnabled ? "可见知识库均为纯向量模式" : "混合检索未启用");
        }

        if (rankings.Sum(a => a.Count) + keywordMatches.Count == 0 && rag.EmptyRetryEnabled)
        {
            var retryThreshold = Math.Max(0d,
                plan.Request.Config.Threshold * Math.Clamp(rag.EmptyRetryThresholdFactor, 0d, 1d));
            var retryTopK = Math.Clamp(plan.TopK * Math.Clamp(rag.EmptyRetryTopKFactor, 1, 5), 1,
                rag.MaxRetrievalCandidates);
            var retryKeywordLimit = Math.Clamp(keywordLimit * Math.Clamp(rag.EmptyRetryTopKFactor, 1, 5),
                1, rag.MaxRetrievalCandidates);
            if (retryThreshold < plan.Request.Config.Threshold || retryTopK > plan.TopK
                || keywordEnabled && retryKeywordLimit > keywordLimit)
            {
                await recallService.SearchVectorsAsync(plan, embedding, retryThreshold, retryTopK, rankings, trace,
                    RetryChannelPrefix, timeoutToken);
                await RecallKeywordsAsync(retryKeywordLimit, RetryChannelPrefix);
                var recovered = rankings.Sum(a => a.Count) + keywordMatches.Count;
                trace.AddStage("degraded_retry", 0, recovered,
                    $"放宽阈值：阈值 {plan.Request.Config.Threshold:0.##}→{retryThreshold:0.##}，TopK {plan.TopK}→{retryTopK}");
                if (recovered == 0 && keywordEnabled && retryThreshold > 0)
                {
                    await recallService.SearchVectorsAsync(plan, embedding, 0d, retryTopK, rankings, trace,
                        RetryChannelPrefix + "vector:", timeoutToken);
                    AiKnowledgeMetrics.EmptyRetryVectorFallbackCount.Add(1);
                    recovered = rankings.Sum(a => a.Count) + keywordMatches.Count;
                    trace.AddStage("degraded_retry", 0, recovered, "纯向量兜底：丢弃关键词通道，阈值归零");
                }
                else if (recovered == 0)
                {
                    trace.AddStage("degraded_retry", 0, 0, keywordEnabled
                        ? "阈值已归零，无需纯向量兜底"
                        : "可见知识库均为纯向量模式，跳过纯向量兜底");
                }
                if (recovered > 0)
                {
                    AiKnowledgeMetrics.EmptyRetryRecoveredCount.Add(1);
                }
            }
            else
            {
                trace.AddStage("degraded_retry", 0, 0, "阈值已为下限且候选数已达上限，重试无意义");
            }
        }

        foreach (var match in rankings.SelectMany(static list => list))
        {
            vectorDebugScores[match.ChunkId] = Math.Max(
                vectorDebugScores.GetValueOrDefault(match.ChunkId), match.Score);
        }
        foreach (var match in keywordMatches)
        {
            termDebugScores[match.ChunkId] = Math.Max(
                termDebugScores.GetValueOrDefault(match.ChunkId), match.Score);
        }
        return new RecallOutcome(rankings, keywordMatches, vectorDebugScores, termDebugScores,
            keywordTsim.Count > 0 ? keywordTsim : null, keywordIdf.Count > 0 ? keywordIdf : null);
    }
}
