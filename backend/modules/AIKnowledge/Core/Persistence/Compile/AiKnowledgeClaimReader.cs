using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// Claim 只读查询：仅返回绑定集合内、库启用且有 ReadBit、文档就绪、分段当前代可见的 Claim 项。
/// 任一不可见库直接过滤，不抛权限异常中断其它可见库；越权与不存在统一返回空列表。
/// </summary>
public sealed class AiKnowledgeClaimReader(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard) : IAiKnowledgeClaimReader
{
    private const int MaxChunkIds = 100;
    private const int MaxLimit = 100;
    private const int DefaultLimit = 60;

    public async Task<IReadOnlyList<KnowledgeClaimItem>> ListByChunksAsync(KnowledgeClaimQuery query,
        CancellationToken ct = default)
    {
        if (query.UserId <= 0 || query.KnowledgeIds is not { Count: > 0 }
            || query.ChunkIds is not { Count: > 0 })
        {
            return [];
        }

        // 只有 ChunkIds 按端口契约截断前 100；KnowledgeIds/DocumentIds 是绑定集合内的过滤条件，
        // 静默截断会漏掉本应返回的库/文档，故只去重去非正数、不设上限。
        var chunkIds = query.ChunkIds.Where(id => id > 0).Distinct().Take(MaxChunkIds).ToArray();
        var knowledgeIds = query.KnowledgeIds.Where(id => id > 0).Distinct().ToArray();
        if (chunkIds.Length == 0 || knowledgeIds.Length == 0)
        {
            return [];
        }

        var visibleSelect = await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, ct);
        var visibleIds = (await visibleSelect
            .Where(a => knowledgeIds.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct)).ToHashSet();
        if (visibleIds.Count == 0)
        {
            return [];
        }

        var limit = Math.Clamp(query.Limit <= 0 ? DefaultLimit : query.Limit, 1, MaxLimit);
        var documentIds = query.DocumentIds?.Where(id => id > 0).Distinct().ToArray();
        var hasDocumentFilter = documentIds is { Length: > 0 };

        var select = fsql.Select<AiKnowledgeClaim, AiKnowledgeChunk, AiKnowledgeDocument>()
            .InnerJoin((claim, chunk, doc) => claim.ChunkId == chunk.Id)
            .InnerJoin((claim, chunk, doc) => claim.DocumentId == doc.Id)
            .Where((claim, chunk, doc) => visibleIds.Contains(claim.KnowledgeId)
                && chunkIds.Contains(claim.ChunkId)
                && claim.KnowledgeId == chunk.KnowledgeId
                && doc.KnowledgeId == claim.KnowledgeId
                && doc.Status == AiKnowledgeDocumentStatus.Ready
                && chunk.IsVisible
                && chunk.IndexGeneration == doc.IndexGeneration);
        if (hasDocumentFilter)
        {
            select = select.Where((claim, chunk, doc) => documentIds!.Contains(claim.DocumentId));
        }

        var rows = await select
            .OrderBy((claim, chunk, doc) => chunk.ChunkNo)
            .OrderBy((claim, chunk, doc) => claim.Id)
            .Limit(limit)
            .ToListAsync((claim, chunk, doc) => new
            {
                Claim = claim,
                ChunkNo = chunk.ChunkNo,
                doc.FileName
            }, ct);

        return rows
            .Select(row => new KnowledgeClaimItem(
                row.Claim.Id,
                row.Claim.ChunkId,
                row.Claim.DocumentId,
                row.Claim.KnowledgeId,
                row.Claim.Statement,
                row.Claim.QuoteStatus == AiKnowledgeClaimQuoteStatus.Exact ? row.Claim.EvidenceQuote : null,
                row.Claim.QuoteStart,
                row.Claim.QuoteEnd,
                row.Claim.QuoteStatus,
                row.ChunkNo,
                row.FileName))
            .ToList();
    }
}
