using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

public sealed partial class IndexVectorPublisher(
    IndexLeaseCoordinator leaseCoordinator,
    IIdGenerator idGenerator,
    IOptions<AiVectorStoreOptions> vectorOptions,
    ILogger<IndexVectorPublisher> logger)
{
    public async Task<bool> PublishAsync(AiKnowledgeIndexRunContext context,
        IReadOnlyList<AiKnowledgeIndexChunk> chunks, int dimension, string? enhanceNote, string? metaFieldsJson,
        string? mediaMetaJson, string digest, AiKnowledgeExtractionDiagnostics diagnostics, bool reused,
        AiKnowledgeOcrSnapshot? baseline = null, CancellationToken ct = default)
    {
        var knowledge = context.Knowledge;
        var lease = context.Lease;
        var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
        var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
            lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
            dimension, knowledge.EmbeddingModelKey);
        if (reused)
        {
            Log.ChunksReused(logger, lease.DocumentId, chunks.Count);
        }
        return await leaseCoordinator.CompleteAsync(lease, chunks, target, enhanceNote, metaFieldsJson, mediaMetaJson,
            digest, diagnostics, baseline, context.EffectiveProofreadJson, context.EffectiveProofreadHash, ct);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "索引 digest 命中，复用上一代分段：documentId={DocumentId}，chunks={ChunkCount}")]
        public static partial void ChunksReused(ILogger logger, long documentId, int chunkCount);
    }
}
