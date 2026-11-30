using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

public interface IAiKnowledgeRepository
{
    Task<AiKnowledgeEntity?> GetAsync(long id, CancellationToken ct = default);
    Task AddAsync(AiKnowledgeEntity entity, CancellationToken ct = default);
    Task<bool> UpdateAsync(AiKnowledgeEntity entity, bool embeddingModelChanged, DateTime nowUtc,
        CancellationToken ct = default);
    Task<bool> DeleteAsync(AiKnowledgeEntity entity, CancellationToken ct = default);

    Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);
    Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default);
    Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request, DateTime nowUtc,
        CancellationToken ct = default);
    Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default);
    Task<bool> ReprocessAsync(long knowledgeId, long documentId, DateTime nowUtc, CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        CancellationToken ct = default);
    Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default);

    Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        DateTime completedAtUtc, CancellationToken ct = default);
    Task<bool> FailAsync(AiKnowledgeIndexLease lease, string error, CancellationToken ct = default);
}

public sealed record AiKnowledgeEmbeddingTarget(long KnowledgeId, string EmbeddingModelKey);

public sealed record AiKnowledgeCitationRow(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    int ChunkNo,
    string Content,
    string FileName,
    string KnowledgeName);
