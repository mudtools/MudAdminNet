using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgeRetriever(AiKnowledgeRetrievalPipeline pipeline) : IKnowledgeRetriever
{
    public Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
        => pipeline.RetrieveAsync(request, false, NoOpRetrievalTraceSink.Instance, null, ct);
}
