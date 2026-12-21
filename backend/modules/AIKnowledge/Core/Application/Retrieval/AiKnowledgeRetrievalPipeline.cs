using System.Diagnostics;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgeRetrievalPipeline(
    RetrievalTargetPreparer targetPreparer,
    QueryEmbeddingService queryEmbeddingService,
    AiKnowledgeRecallOrchestrator recallOrchestrator,
    AiKnowledgePostRetrievalPipeline postRetrievalPipeline,
    AiKnowledgeKnnRefiner knnRefiner,
    RetrievalCitationAssembler citationAssembler)
{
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
        var candidates = await citationAssembler.ResolveCandidatesAsync(best, timeoutToken);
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
        return await citationAssembler.AssembleAsync(plan, ordered, trace, timeoutToken);
    }
}
