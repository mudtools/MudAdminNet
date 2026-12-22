using Mediator;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class AiKnowledgeIndexer(AiKnowledgeIndexingPipeline pipeline)
{
    public Task<bool> IndexAsync(long documentId, CancellationToken ct = default)
        => pipeline.IndexAsync(new AiKnowledgeIndexRunContext(documentId, ct));
}
