using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>人工校对稿端口：草稿与已发布两份稀疏差异页载荷的读写。</summary>
public interface IAiKnowledgeOcrCorrectionStore
{
    Task<AiKnowledgeOcrCorrection?> GetCorrectionAsync(long documentId, CancellationToken ct = default);

    /// <summary>按文档主键批量查询校对稿，供列表生效标记一次 IN 查询。</summary>
    Task<IReadOnlyList<AiKnowledgeOcrCorrection>> GetCorrectionsByDocumentIdsAsync(
        IReadOnlyCollection<long> documentIds, CancellationToken ct = default);

    /// <summary>写入校对稿：期望版本为空时插入，否则按乐观锁覆盖既有行。</summary>
    Task SaveCorrectionAsync(AiKnowledgeOcrCorrection correction, int? expectedVersion,
        CancellationToken ct = default);

    Task<int> DeleteCorrectionsByDocumentIdAsync(long documentId, CancellationToken ct = default);
}
