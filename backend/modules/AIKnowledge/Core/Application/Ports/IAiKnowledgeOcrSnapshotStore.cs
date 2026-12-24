using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>OCR 基线快照端口：按代次留档，供校对编辑器读取、重跑合并回溯与索引完成链路写入。</summary>
public interface IAiKnowledgeOcrSnapshotStore
{
    /// <summary>取文档最近一代基线快照（同文档多代留档时按主键倒序取最新）。</summary>
    Task<AiKnowledgeOcrSnapshot?> GetSnapshotAsync(long documentId, CancellationToken ct = default);

    /// <summary>按主键读取指定代次快照；校对稿合并刷新需要旧基线行文本。</summary>
    Task<AiKnowledgeOcrSnapshot?> GetSnapshotByIdAsync(long id, CancellationToken ct = default);

    /// <summary>批量查询存在基线快照的文档主键，供列表能力位一次 IN 查询。</summary>
    Task<IReadOnlyList<long>> ListSnapshotDocumentIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default);

    /// <summary>写入新一代快照：快照只追加不覆盖，保证重跑前的基线可被合并回溯。</summary>
    Task SaveSnapshotAsync(AiKnowledgeOcrSnapshot snapshot, int? expectedVersion, CancellationToken ct = default);

    Task<int> DeleteSnapshotsByDocumentIdAsync(long documentId, CancellationToken ct = default);
}
