namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class AiKnowledgeIndexer(AiKnowledgeIndexingPipeline pipeline)
{
    public Task<bool> IndexAsync(long documentId, CancellationToken ct = default)
        => pipeline.IndexAsync(new AiKnowledgeIndexRunContext(documentId, ct));
}
