using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Options;
using System.Diagnostics;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgeRetrievalPipeline(
    RetrievalTargetPreparer targetPreparer,
    QueryEmbeddingService queryEmbeddingService,
    AiKnowledgeRecallOrchestrator recallOrchestrator,
    AiKnowledgePostRetrievalPipeline postRetrievalPipeline,
    AiKnowledgeKnnRefiner knnRefiner,
    RetrievalCitationAssembler citationAssembler,
    IEnumerable<IDecisionJudge> decisionJudges)
{
    /// <summary>候选片段进入判官 prompt 的字符上限，超出截断（与判官侧预算一致）。</summary>
    private const int JudgeSnippetChars = 1_500;
    public async Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        bool expandQueries, IRetrievalTraceSink trace, Dictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns,
        CancellationToken ct)
    {
        IReadOnlyList<string>? alternativeQueries = request.AlternativeQueries;
        if (expandQueries)
        {
            alternativeQueries = await queryEmbeddingService.ExpandPreviewQueriesAsync(request.KnowledgeIds,
                request.Question, request.UserId, ct);
        }
        var normalized = request with { AlternativeQueries = alternativeQueries };
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            return await RetrieveCoreAsync(normalized, trace, breakdowns, ct);
        }
        finally
        {
            AiKnowledgeMetrics.RetrievalDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    private async Task<AiKnowledgeRetrievalResult> RetrieveCoreAsync(AiKnowledgeRetrievalRequest request,
        IRetrievalTraceSink trace, Dictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns,
        CancellationToken ct)
    {
        using var plan = await targetPreparer.PrepareAsync(request, trace, ct);
        if (plan is null)
        {
            return RetrievalResultFactory.Empty();
        }
        var timeoutToken = plan.TimeoutToken;
        var queries = QueryEmbeddingService.BuildQueries(plan);
        var embedding = await queryEmbeddingService.EmbedAsync(plan, queries, timeoutToken);
        var recall = await recallOrchestrator.ExecuteAsync(plan, embedding, trace, timeoutToken);
        var best = AiKnowledgeFusionProcessor.Fuse(plan, recall, trace);
        if (best.Count == 0)
        {
            return RetrievalResultFactory.Empty();
        }
        var candidates = await citationAssembler.ResolveCandidatesAsync(best, trace, timeoutToken);
        if (candidates.Length == 0)
        {
            return RetrievalResultFactory.Empty();
        }
        var run = new RetrievalRun(plan, embedding, recall, trace, timeoutToken);
        if (AiRagOptions.NormalizeFusionMode(plan.Rag.FusionMode) == AiRagOptions.FusionModeKnn)
        {
            candidates = await knnRefiner.RefineAsync(run, candidates, timeoutToken);
        }
        var ordered = await postRetrievalPipeline.ProcessAsync(run, candidates, breakdowns, ct);
        if (ordered.Count == 0)
        {
            return RetrievalResultFactory.Empty();
        }
        ordered = await ApplyDecisionJudgeAsync(plan, ordered, trace, timeoutToken);
        if (ordered.Count == 0)
        {
            return RetrievalResultFactory.Empty();
        }
        return await citationAssembler.AssembleAsync(plan, ordered, trace, timeoutToken);
    }

    /// <summary>
    /// 候选相关性判官：对进入上下文的候选按问题意图打分过滤。
    /// 判官未装配 / 关闭 / 熔断或调用失败时返回「全部保留」并记录轨迹，不阻断检索。
    /// </summary>
    private async Task<List<CitationCandidate>> ApplyDecisionJudgeAsync(RetrievalPlan plan,
        List<CitationCandidate> ordered, IRetrievalTraceSink trace, CancellationToken ct)
    {
        var decisionJudge = decisionJudges.FirstOrDefault();
        if (decisionJudge is null)
        {
            trace.AddStage("judge", ordered.Count, ordered.Count, "未装配候选判官，全部保留");
            return ordered;
        }

        var request = new AiDecisionJudgeRequest(plan.Request.UserId, plan.Request.Question,
            ordered.Select(candidate => new AiDecisionJudgeCandidate(candidate.Row.ChunkId,
                    candidate.Row.DocumentId,
                    candidate.Row.KnowledgeId,
                    candidate.Row.FileName,
                    candidate.Row.Heading,
                    candidate.Row.Content.Length <= JudgeSnippetChars
                        ? candidate.Row.Content
                        : candidate.Row.Content[..JudgeSnippetChars],
                    candidate.Score))
                .ToArray(),
            Intent: plan.Request.JudgeIntent ?? plan.Request.Question,
            Side: AiDecisionJudgeSides.Snippet,
            ToolName: "search_knowledge",
            KeepTopN: plan.Rag.Judge.KeepTopN);
        var outcome = await decisionJudge.JudgeAsync(request, ct);
        if (outcome.Degraded)
        {
            // 降级口径：全部保留 + 轨迹记原因（指标由判官实现统一记录）；调用方不重试（判官内部已有超时与熔断）。
            trace.AddStage("judge", ordered.Count, ordered.Count, $"判官降级（{outcome.Reason}），全部保留");
            return ordered;
        }

        var kept = outcome.KeptChunkIds.ToHashSet();
        var filtered = ordered.Where(candidate => kept.Contains(candidate.Row.ChunkId)).ToList();
        // 指标由判官实现统一记录（kept/dropped），此处不再重复计数。
        trace.AddStage("judge", ordered.Count, filtered.Count, $"判官过滤后保留 {filtered.Count}/{ordered.Count}");

        return filtered;
    }
}
