using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Dtos;
using System.Diagnostics;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgePreviewer(
    AiKnowledgeRetrievalPipeline pipeline,
    AiKnowledgePreviewMapper mapper,
    ICurrentUser currentUser) : IAiKnowledgePreviewer
{
    public async Task<AiKnowledgePreviewVo> PreviewAsync(AiKnowledgePreviewBo request, CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var trace = request.IncludeTrace ? new RetrievalTraceCollector() : null;
        var breakdowns = trace is null ? null : new Dictionary<long, AiKnowledgeSimilarityBreakdown>();
        var userId = currentUser.UserId ?? 0;
        var result = await pipeline.RetrieveAsync(new AiKnowledgeRetrievalRequest(
            userId, 0, 0, request.Query, request.KnowledgeIds,
            new AiAgentKnowledgeConfig(true, request.TopK, request.Threshold, null, false, null,
                request.RerankModelKey),
            MaxContextChars: 12_000,
            MetadataFilter: request.MetadataFilter,
            MetadataKeys: request.MetadataKeys),
            request.EnableQueryExpansion,
            trace is null ? NoOpRetrievalTraceSink.Instance : trace,
            breakdowns,
            ct);
        var items = await mapper.MapAsync(result, request.Query, breakdowns, ct);
        return new AiKnowledgePreviewVo(items, (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            trace?.Build());
    }
}
