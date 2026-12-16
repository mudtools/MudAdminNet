using System.Diagnostics;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgeRetriever(AiKnowledgeRetrievalPipeline pipeline) : IKnowledgeRetriever
{
    public Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
        => pipeline.RetrieveAsync(request, false, NoOpRetrievalTraceSink.Instance, null, ct);
}
