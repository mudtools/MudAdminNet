using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;

/// <summary>
/// 探针持久化实现：只读投影，不含权限裁决（由应用服务的访问守卫先行完成）。
/// </summary>
public sealed class AiKnowledgeProbeStore(IFreeSql fsql) : IAiKnowledgeProbeStore
{
    /// <summary>单次扫描块数硬上限：全库定位不得无限制拉取正文。</summary>
    private const int MaxScanChunks = 5_000;

    public async Task<IReadOnlyList<AiKnowledgeChunkScanRow>> ListVisibleChunkScansAsync(long knowledgeId,
        int maxChunks, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }

        var limit = Math.Clamp(maxChunks, 1, MaxScanChunks);
        return await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument>()
            .InnerJoin((chunk, document) => chunk.DocumentId == document.Id)
            .Where((chunk, document) => chunk.KnowledgeId == knowledgeId
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && chunk.IsVisible
                && chunk.Content != "")
            .OrderBy((chunk, document) => chunk.Id)
            .Limit(limit)
            .ToListAsync((chunk, document) => new AiKnowledgeChunkScanRow(chunk.Id, chunk.DocumentId,
                chunk.ChunkNo, chunk.Heading, chunk.Content, document.FileName, document.Code), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeDocumentSummaryRow>> ListDocumentSummariesAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        var documents = documentIds?.Distinct().ToArray();
        if (ids.Length == 0 || documents is { Length: 0 })
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => ids.Contains(a.KnowledgeId) && documents!.Contains(a.Id))
            .ToListAsync(a => new AiKnowledgeDocumentSummaryRow(a.Id, a.FileName, a.Code), ct);
    }
}
