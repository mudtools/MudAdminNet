namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>
/// 可扫描正文块行（全库定位用）：仅含定位与摘要所需字段；
/// 调用方须先经访问守卫完成 ReadBit 裁决，可见性不再重复过滤。
/// </summary>
public sealed record AiKnowledgeChunkScanRow(
    long ChunkId,
    long DocumentId,
    int ChunkNo,
    string? Heading,
    string Content,
    string FileName,
    string? DocumentCode);

/// <summary>文档摘要行（定位结果展示用）。</summary>
public sealed record AiKnowledgeDocumentSummaryRow(long DocumentId, string FileName, string? DocumentCode);

/// <summary>
/// Agentic 检索探针持久化端口：为正则定位与元数据精筛提供原始行，不含打分与装配逻辑。
/// </summary>
public interface IAiKnowledgeProbeStore
{
    /// <summary>
    /// 列出单库已就绪文档中的可见非空正文块（按主键升序），最多 <paramref name="maxChunks"/> 条。
    /// 权限与可见性由调用方（应用服务）先行裁决。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeChunkScanRow>> ListVisibleChunkScansAsync(long knowledgeId, int maxChunks,
        CancellationToken ct = default);

    /// <summary>按文档主键批量读取展示用摘要行。</summary>
    Task<IReadOnlyList<AiKnowledgeDocumentSummaryRow>> ListDocumentSummariesAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default);
}
