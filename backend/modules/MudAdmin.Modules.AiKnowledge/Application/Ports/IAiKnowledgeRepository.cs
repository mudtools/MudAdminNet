using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

public interface IAiKnowledgeRepository
{
    Task<AiKnowledgeEntity?> GetAsync(long id, CancellationToken ct = default);
    Task<bool> ExistsByNameAsync(string name, long? excludeId, CancellationToken ct = default);
    Task AddAsync(AiKnowledgeEntity entity, CancellationToken ct = default);
    /// <summary>
    /// 更新知识库。<paramref name="requiresReindex"/> 为 true 时把库内全部文档重置为待索引并推进代次：
    /// 更换 Embedding 模型（既有语义）与修改分块数值覆盖都会让已有分段与向量失效，
    /// 不重建就会出现"新配置只对之后上传的文档生效"的半生效状态。
    /// </summary>
    Task<bool> UpdateAsync(AiKnowledgeEntity entity, bool requiresReindex, DateTime nowUtc,
        CancellationToken ct = default);
    Task<bool> DeleteAsync(AiKnowledgeEntity entity, CancellationToken ct = default);

    Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);

    /// <summary>
    /// 读取指定分段的本地向量（用于检索后处理去重，避免再次调用 embedding）。
    /// 返回 chunkId → 向量；缺失的 id 不在字典中。
    /// </summary>
    Task<IReadOnlyDictionary<long, ReadOnlyMemory<float>>> ListChunkVectorsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);

    /// <summary>
    /// 关键词召回：在可见且已发布的知识库分段中检索，返回候选（未打分）。
    /// <para>
    /// <paramref name="query"/> 为原始问题，用于数据库全文索引（SQLite FTS5 / PostgreSQL pg_trgm）；
    /// <paramref name="keywords"/> 仍由 <c>AiKnowledgeKeywordSearch.Tokenize</c> 产生，供 LIKE 降级与内存打分。
    /// 全文索引不可用、未启用或查询词过短时自动回退 LIKE，打分与排序始终由
    /// <c>AiKnowledgeKeywordSearch</c> 在内存完成，保证 RRF 语义不变。
    /// </para>
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, CancellationToken ct = default);
    Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default);
    Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request, DateTime nowUtc,
        CancellationToken ct = default);
    Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default);
    Task<bool> ReprocessAsync(long knowledgeId, long documentId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>知识库下直传文档的 OSS 主键（SourceDocumentId 为 NULL）；文档中心导入的文件不在此列。</summary>
    Task<IReadOnlyList<long>> ListDirectDocumentOssIdsAsync(long knowledgeId, CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        CancellationToken ct = default);
    Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default);

    Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime completedAtUtc, CancellationToken ct = default,
        string? enhanceNote = null);
    Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, CancellationToken ct = default,
        string? enhanceNote = null);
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
    string KnowledgeName,
    int TokenCount,
    int StartPosition,
    int EndPosition,
    string? Heading,
    int? Page,
    string? ParentContent,
    string PrefixText = "");

public sealed record AiKnowledgeKeywordChunk(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    string Content,
    string? Keywords = null,
    string? Questions = null);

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
