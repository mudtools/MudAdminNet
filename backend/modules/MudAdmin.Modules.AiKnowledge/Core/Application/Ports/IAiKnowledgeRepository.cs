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

    /// <summary>仅推进并发版本（不改其它字段），用于授权等需要串行化写入的路径；版本不匹配返回 false。</summary>
    Task<bool> TouchVersionAsync(long id, int expectedVersion, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteAsync(AiKnowledgeEntity entity, CancellationToken ct = default);

    Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
    Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);

    /// <summary>
    /// 读取隐藏父行正文（父子检索提升用）；键为 (文档ID, 父块键)，缺失的键不在结果中。
    /// 父块键内容哈希自父块正文，跨代次同键即同文，无需按代次过滤。
    /// </summary>
    Task<IReadOnlyDictionary<(long DocumentId, string ParentKey), string>> ListParentContentsAsync(
        IReadOnlyCollection<long> documentIds, IReadOnlyCollection<string> parentKeys,
        CancellationToken ct = default);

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
        string query, IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default);

    /// <summary>
    /// 读取可见知识库下的文档元数据（检索前过滤用）；<paramref name="documentIds"/> 为空表示全部。
    /// 只返回 <c>meta_fields_json</c> 非空的文档，避免把无元数据的文档带进内存求值。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeDocumentMetaRow>> ListDocumentMetadataAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long>? documentIds = null,
        CancellationToken ct = default);
    Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default);

    /// <summary>
    /// 文档中心导入：只在真正新增文档时调用 <paramref name="allocateCode"/> 取号，
    /// 已导入/软删跳过不耗号（编号允许空洞，但不做无意义消耗）。
    /// </summary>
    Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request,
        Func<CancellationToken, Task<string>> allocateCode, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default);
    Task<bool> ReprocessAsync(long knowledgeId, long documentId, string ocrMode, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>知识库下直传文档的 OSS 主键（SourceDocumentId 为 NULL）；文档中心导入的文件不在此列。</summary>
    Task<IReadOnlyList<long>> ListDirectDocumentOssIdsAsync(long knowledgeId, CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        CancellationToken ct = default);
    Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default);

    Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default);
    Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default);

    /// <summary>读取指定代次的已存在分段（重跑 digest 命中时复用，不重新解析/增强）。</summary>
    Task<IReadOnlyList<AiKnowledgeReusableChunk>> ListReusableChunksAsync(long documentId, int generation,
        CancellationToken ct = default);
    Task<bool> FailAsync(AiKnowledgeIndexLease lease, string errorMessage,
        DocumentOcrFailureKind ocrFailureKind = DocumentOcrFailureKind.None, CancellationToken ct = default);

    /// <summary>写索引阶段/进度（仅当前租约持有者）；不推进版本、不改租约。</summary>
    Task ReportIndexProgressAsync(long documentId, int generation, DateTime leaseUntil, int stage, int progress,
        CancellationToken ct = default);

    /// <summary>批次边界检查取消标志；旧代次返回 false。</summary>
    Task<bool> IsCancelRequestedAsync(long documentId, int generation, CancellationToken ct = default);

    /// <summary>用户请求取消：待处理/失败直接转 Cancelled；处理中只置标志，等索引器收口。</summary>
    Task<bool> RequestCancelAsync(long knowledgeId, long documentId, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>索引器收口取消：置 Cancelled 并释放租约。</summary>
    Task<bool> CancelIndexAsync(AiKnowledgeIndexLease lease, DateTime nowUtc, CancellationToken ct = default);

    Task<IReadOnlyList<AiKnowledgeRetrievalTarget>> ListRetrievalTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);

    /// <summary>库级检索融合口径（向量权重覆盖与纯向量开关）；用于查询期加权融合，不触发重建。</summary>
    Task<IReadOnlyList<AiKnowledgeRetrievalSetting>> ListRetrievalSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);

    /// <summary>
    /// 库级查询增强口径（PRD-25 §4.4）：召回测试按库开关决定是否出现多查询扩展选项。
    /// 纯查询期策略，变更不触发重建。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeQueryExpansionSetting>> ListQueryExpansionSettingsAsync(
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

    /// <summary>清理失败；返回是否已转入死信（达到失败上限，停止自动重试）。</summary>
    Task<bool> FailVectorDeleteAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, DateTime nowUtc, int maxFailures,
        CancellationToken ct = default);

    /// <summary>人工重置死信，回到待清理。</summary>
    Task ResetVectorDeleteDeadLetterAsync(long knowledgeId, long deleteId, CancellationToken ct = default);
}

public sealed record AiKnowledgeEmbeddingTarget(long KnowledgeId, string EmbeddingModelKey);

/// <summary>库级检索口径：<see cref="VectorSimilarityWeight"/> 为 null 时沿用全局；<see cref="VectorOnly"/> 为 null 时按全局混合检索开关。</summary>
public sealed record AiKnowledgeRetrievalSetting(long KnowledgeId, double? VectorSimilarityWeight, bool? VectorOnly,
    bool RankFeatureEnabled = false, string? MetadataSchemaJson = null);

/// <summary>库级查询增强口径：<see cref="Enabled"/> 关闭时预览端不展示该选项，<see cref="ModelKey"/> 留空表示按默认 Chat 模型。</summary>
public sealed record AiKnowledgeQueryExpansionSetting(long KnowledgeId, bool Enabled, string? ModelKey);

public sealed record AiKnowledgeCitationRow(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    int ChunkNo,
    string Content,
    string FileName,
    string DocumentCode,
    string KnowledgeName,
    int TokenCount,
    int StartPosition,
    int EndPosition,
    string? Heading,
    int? Page,
    string? ParentKey,
    string PrefixText = "",
    string? Keywords = null,
    string? Questions = null,
    /// <summary>标题位：分块所属章节标题（面包屑），供重排术语加权 title×2。</summary>
    string? Title = null,
    /// <summary>重要关键词位：增强产出的关键词，供重排术语加权 importantKeyword×5。</summary>
    string? ImportantKeyword = null,
    /// <summary>页内纵坐标（pt，左上原点 y 向下）；缺失时为 null，供 PDF 定位查看器画框。</summary>
    double? Top = null,
    /// <summary>页内横坐标（pt）；缺失时为 null。</summary>
    double? Left = null);

public sealed record AiKnowledgeKeywordChunk(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    string Content,
    string? Keywords = null,
    string? Questions = null);

/// <summary>文档元数据行（检索前过滤用）；<see cref="MetaFieldsJson"/> 为 JSON 对象，缺失时为 null。</summary>
public sealed record AiKnowledgeDocumentMetaRow(
    long DocumentId,
    long KnowledgeId,
    string? MetaFieldsJson);

/// <summary>可复用分段（上一代成功索引产物）；只含重建目标所需字段，向量重新计算。</summary>
/// <remarks>
/// <see cref="IsVisible"/> 为 false 的行是隐藏父行：复用时不重新 embedding，
/// 仍按行持久化以保留 <see cref="ParentKey"/> 提升关系。
/// </remarks>
public sealed record AiKnowledgeReusableChunk(
    int ChunkNo,
    string Content,
    int TokenCount,
    int StartPosition,
    int EndPosition,
    string? Heading,
    int? Page,
    double? Top,
    double? Left,
    string? ParentKey,
    bool IsVisible,
    string PrefixText,
    string? Keywords,
    string? Questions,
    string? SemanticSource = null,
    string? SemanticDescription = null,
    /// <summary>块级摘要（PRD-25 §4.2.3）；复用时随分段一起保留并重新参与向量拼接。</summary>
    string? Summary = null);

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
