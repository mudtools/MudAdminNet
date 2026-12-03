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
        AiVectorTargetSnapshot target, DateTime completedAtUtc, CancellationToken ct = default);
    Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, CancellationToken ct = default);
    Task<bool> FailAsync(AiKnowledgeIndexLease lease, string errorMessage, CancellationToken ct = default);

    Task<IReadOnlyList<AiKnowledgeRetrievalTarget>> ListRetrievalTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
    Task<AiVectorOutboxWork?> ClaimVectorOutboxAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default);
    Task MarkVectorUpsertedAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        CancellationToken ct = default);
    Task PublishVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default);
    Task FailVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, CancellationToken ct = default);

    Task<AiVectorDeleteWork?> ClaimVectorDeleteAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default);
    Task MarkVectorDeleteCleanedAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default);
    Task FailVectorDeleteAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, CancellationToken ct = default);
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

public sealed record AiKnowledgeRetrievalTarget(
    long KnowledgeId,
    long DocumentId,
    int Generation,
    AiVectorTargetSnapshot Target);

public sealed record AiVectorOutboxWork(
    long OutboxId,
    int Version,
    string OwnerId,
    DateTime LeaseUntil,
    AiVectorTargetSnapshot Target,
    IReadOnlyList<AiVectorRecord> Records,
    bool RequiresUpsert);

public sealed record AiVectorDeleteWork(
    long DeleteId,
    int Version,
    string OwnerId,
    DateTime LeaseUntil,
    AiVectorTargetSnapshot Target,
    IReadOnlyList<string> VectorIds);
