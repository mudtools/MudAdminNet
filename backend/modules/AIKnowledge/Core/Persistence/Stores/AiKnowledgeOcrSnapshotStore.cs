using FreeSql;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

public sealed class AiKnowledgeOcrSnapshotStore(IFreeSql fsql, IIdGenerator idGenerator)
    : IAiKnowledgeOcrSnapshotStore
{
    public async Task<AiKnowledgeOcrSnapshot?> GetSnapshotAsync(long documentId, CancellationToken ct = default)
        // 同文档多代留档：雪花主键单调递增，最近一代即最大 Id。
        => await fsql.Select<AiKnowledgeOcrSnapshot>().Where(a => a.DocumentId == documentId)
            .OrderByDescending(a => a.Id).FirstAsync(ct);

    /// <inheritdoc />
    public async Task<AiKnowledgeOcrSnapshot?> GetSnapshotByIdAsync(long id, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeOcrSnapshot>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<long>> ListSnapshotDocumentIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeOcrSnapshot>()
            .Where(a => documentIds.Contains(a.DocumentId))
            .ToListAsync(a => a.DocumentId, ct);
    }

    /// <inheritdoc />
    public Task SaveSnapshotAsync(AiKnowledgeOcrSnapshot snapshot, int? expectedVersion,
        CancellationToken ct = default)
        // 只追加不覆盖：旧代次基线供重跑后校对稿合并回溯，版本随代次单调递增。
        => AiKnowledgeOcrSnapshotAppender.AppendAsync(fsql, idGenerator, snapshot, expectedVersion, ct);

    public async Task<int> DeleteSnapshotsByDocumentIdAsync(long documentId, CancellationToken ct = default)
        => await fsql.Delete<AiKnowledgeOcrSnapshot>().Where(a => a.DocumentId == documentId)
            .ExecuteAffrowsAsync(ct);
}
