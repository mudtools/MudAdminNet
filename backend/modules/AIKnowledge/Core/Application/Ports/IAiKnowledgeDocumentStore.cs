using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>知识文档的持久化端口：直传/导入落库、删除重跑、待索引扫描与可复用分段读取。</summary>
public interface IAiKnowledgeDocumentStore
{
    Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default);
    Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default);

    /// <summary>
    /// 文档中心导入：只在真正新增文档时调用 <paramref name="allocateCode"/> 取号，
    /// 已导入/软删跳过不耗号（编号允许空洞，但不做无意义消耗）。
    /// </summary>
    Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request,
        Func<CancellationToken, Task<string>> allocateCode, DateTime nowUtc, CancellationToken ct = default);

    Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default);

    /// <summary>
    /// 重跑文档；<paramref name="keepProofread"/> 为 false 时清空校对生效状态，
    /// 为 true（默认）时保留已发布/草稿校对供索引完成后合并。
    /// </summary>
    Task<bool> ReprocessAsync(long knowledgeId, long documentId, string ocrMode, DateTime nowUtc,
        string? parseProfile = null, bool keepProofread = true, CancellationToken ct = default);

    /// <summary>
    /// 提交（或清除）人工切块边界并按当前解析档重跑文档：边界结构已在命令期校验，
    /// 坐标契约由索引期结合全文复验；复用 <see cref="ReprocessAsync"/> 的重跑收口。
    /// </summary>
    Task<bool> ApplyManualBoundariesAsync(long knowledgeId, long documentId, string? manualBoundariesJson,
        DateTime nowUtc, CancellationToken ct = default);

    /// <summary>重算并落库人工校对生效状态（草稿保存/丢弃后调用）。</summary>
    Task SetProofreadStatusAsync(long documentId, string proofreadStatus, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>接受校对发布：置待同步态并推进生效状态。</summary>
    Task AcceptProofreadPublishAsync(long documentId, bool isActive, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>知识库下直传文档的 OSS 主键（SourceDocumentId 为 NULL）；文档中心导入的文件不在此列。</summary>
    Task<IReadOnlyList<long>> ListDirectDocumentOssIdsAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>
    /// 知识库下全部文档的媒体对象主键（附件 + 多模态缩略图，含逻辑删除的历史文档）；
    /// 元数据无法解析的文档随附在 <see cref="AiKnowledgeMediaOssIds.UnparsedDocumentIds"/>，
    /// 供删除端注记，避免静默漏清。
    /// </summary>
    Task<AiKnowledgeMediaOssIds> ListKnowledgeMediaOssIdsAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>
    /// 扫描待索引文档；<paramref name="minPendingAgeSeconds"/> 非空时只返回停留超过该秒数的，
    /// 供事件驱动即时派发之外的兜底任务过滤刚入队的文档。
    /// </summary>
    Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        int? minPendingAgeSeconds = null, CancellationToken ct = default);

    /// <summary>读取指定代次的已存在分段（重跑 digest 命中时复用，不重新解析/增强）。</summary>
    Task<IReadOnlyList<AiKnowledgeReusableChunk>> ListReusableChunksAsync(long documentId, int generation,
        CancellationToken ct = default);
}

/// <summary>
/// 知识库级媒体清理清单：可解析文档的附件/缩略图对象主键（去重）+ 元数据非法无法解析的文档号。
/// </summary>
public sealed record AiKnowledgeMediaOssIds(IReadOnlyList<long> OssIds, IReadOnlyList<long> UnparsedDocumentIds);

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
    int? HeadingLevel,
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
    /// <summary>块级摘要；复用时随分段一起保留并重新参与向量拼接。</summary>
    string? Summary = null,
    /// <summary>切块来源：auto/manual/dsl。</summary>
    string SourceKind = "auto",
    /// <summary>产出本代分块的 DSL 管线版本；内置切分为 null。</summary>
    long? PipelineVersionId = null,
    /// <summary>多模态媒体引用 JSON；无媒体为 null。</summary>
    string? MediaRefsJson = null,
    /// <summary>embedding 输入快照 JSON；digest 命中复用时原样携带，保证判据不因复用而丢失。</summary>
    string? EmbeddingInputJson = null,
    /// <summary>上一代向量字节；digest 命中且维度一致时直接复用，不再重新嵌入。</summary>
    byte[]? Vector = null,
    /// <summary>上一代向量状态；用于原样保留 truncated_embedded 等事实。</summary>
    string? VectorStatus = null,
    /// <summary>上一代缺向量原因码。</summary>
    string? VectorReasonCode = null,
    /// <summary>上一代向量维度；无有效向量为 0。</summary>
    int VectorDimension = 0,
    /// <summary>上一代块内容类别：text/table/placeholder/hidden_parent，复用时原样保留。</summary>
    string? ContentKind = null);
