using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译产物只读查询：仅当编译状态为已就绪时返回产物，避免把编译中途的部分数据当结果展示。
/// </summary>
public sealed class AiKnowledgeCompileArtifactReader(IFreeSql fsql)
    : IAiKnowledgeCompileArtifactReader
{
    public async Task<IReadOnlyList<AiKnowledgeStructureNode>> LoadTreeAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (!await IsReadyAsync(knowledgeId, documentId, ct))
        {
            return [];
        }
        // FreeSql 的 ISelect 不暴露稳定的多列 ThenBy 链式 API，此处取数后在内存内排序（单文档节点规模可控）。
        var nodes = await fsql.Select<AiKnowledgeStructureNode>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.TreeKind == AiKnowledgeStructureNode.TreeKindStructural)
            .ToListAsync(ct);
        return [.. nodes.OrderBy(a => a.Level).ThenBy(a => a.OrderNo)];
    }

    public async Task<IReadOnlyList<AiKnowledgePageIndex>> LoadPagesAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (!await IsReadyAsync(knowledgeId, documentId, ct))
        {
            return [];
        }
        return await fsql.Select<AiKnowledgePageIndex>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .OrderBy(a => a.PageNo)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeWiki>> LoadWikiAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (!await IsReadyAsync(knowledgeId, documentId, ct))
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeWiki>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
    }

    private async Task<bool> IsReadyAsync(long knowledgeId, long documentId, CancellationToken ct)
    {
        if (knowledgeId <= 0 || documentId <= 0)
        {
            return false;
        }
        var state = await fsql.Select<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .FirstAsync(ct);
        return state is { Status: AiKnowledgeCompileStatus.Ready };
    }
}
