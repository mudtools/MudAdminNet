using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;


namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 知识文档只读读取器（Agentic 检索工具）：列可见文档、按主键读分段、派生文档大纲。
/// <para>
/// 只读投影，不引入解析与索引副作用；权限口径与引用过滤一致：
/// ReadBit ∩ 库启用 ∩ 文档 Ready，且只返回有正文的分段（空正文占位块不可作为资料阅读）。
/// </para>
/// </summary>
public sealed class AiKnowledgeDocumentReader(IFreeSql fsql, IAiKnowledgeAccessGuard accessGuard)
    : IAiKnowledgeDocumentReader
{
    /// <summary>列文档默认上限（与 PRD 工具契约一致，防御调用方传入超大值）。</summary>
    public const int MaxListLimit = 20;

    public async Task<IReadOnlyList<AiDocumentMeta>> ListVisibleDocumentsAsync(long userId,
        IReadOnlyCollection<long> knowledgeIds, int limit, CancellationToken ct = default)
    {
        var allowed = await AllowedKnowledgeIdsAsync(knowledgeIds, ct);
        if (allowed.Length == 0)
        {
            return [];
        }
        var take = Math.Clamp(limit, 1, MaxListLimit);
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => allowed.Contains(a.KnowledgeId) && a.Status == AiKnowledgeDocumentStatus.Ready)
            .OrderByDescending(a => a.IndexedAt)
            .OrderByDescending(a => a.Id)
            .Limit(take)
            .ToListAsync(a => new AiDocumentMeta(a.Id, a.KnowledgeId, a.FileName, a.Code, a.ChunkCount,
                a.IndexedAt), ct);
    }

    public async Task<AiDocumentChunkReadResult?> ReadChunkAsync(long userId, long documentId, long chunkId,
        IReadOnlyCollection<long>? allowedKnowledgeIds, CancellationToken ct = default)
    {
        // 绑定集合为空表示本轮没有任何可检索目标（总闸关闭/未绑定），一律拒绝，不得回退到「仅按用户权限」口径。
        if (userId <= 0 || documentId <= 0 || chunkId <= 0
            || allowedKnowledgeIds is not { Count: > 0 })
        {
            return null;
        }

        var boundIds = allowedKnowledgeIds.Where(id => id > 0).ToHashSet();
        var row = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeBase>()
            .InnerJoin((chunk, document, knowledge) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge) => chunk.KnowledgeId == knowledge.Id)
            .Where((chunk, document, knowledge) => chunk.Id == chunkId
                && document.Id == documentId
                && !string.IsNullOrEmpty(chunk.Content)
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled)
            .FirstAsync((chunk, document, knowledge) => new
            {
                chunk.Id,
                chunk.DocumentId,
                chunk.KnowledgeId,
                KnowledgeName = knowledge.Name,
                chunk.ChunkNo,
                document.FileName,
                document.Code,
                chunk.Content,
                chunk.Heading,
                chunk.Page,
                chunk.StartPosition,
                chunk.EndPosition
            }, ct);
        // 与引用过滤、结构导航同口径：先按当轮绑定集合与可见性裁决库，再确认分段确属该文档，
        // 避免越权读取绑定外库或同号分段。
        if (row is null || !boundIds.Contains(row.KnowledgeId) || !await CanReadKnowledgeAsync(row.KnowledgeId, ct))
        {
            return null;
        }
        return new AiDocumentChunkReadResult(row.Id, row.DocumentId, row.KnowledgeId, row.KnowledgeName,
            row.ChunkNo, row.FileName, row.Code, row.Content, row.Heading, row.Page, row.StartPosition,
            row.EndPosition);
    }

    /// <summary>当前用户可见（ReadBit）且仍启用的库标识集合。</summary>
    private async Task<long[]> AllowedKnowledgeIdsAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct)
    {
        var ids = knowledgeIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return (await (await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct)).ToArray();
    }

    /// <summary>单库读取裁决：不可见或未启用一律拒绝（与原文读取同口径）。</summary>
    private async Task<bool> CanReadKnowledgeAsync(long knowledgeId, CancellationToken ct)
        => knowledgeId > 0 && await accessGuard.CanAccessAsync(knowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);
}
