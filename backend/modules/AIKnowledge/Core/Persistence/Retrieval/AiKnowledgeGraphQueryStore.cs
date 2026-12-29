using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;

/// <summary>
/// 图谱产物只读持久化：摘要统计、逐跳邻接数据、断言与证据正文加载。
/// 读取不写库；越权剔除统一由证据加载处完成（可见库 + 就绪文档 + 可见分段 + 非空正文）。
/// </summary>
public sealed class AiKnowledgeGraphQueryStore(IFreeSql fsql) : IAiKnowledgeGraphQueryStore
{
    /// <summary>单次查询行数硬上限：工具护栏与摘要统计都不得绕过它拉全库。</summary>
    private const int MaxRowsPerQuery = 2_000;

    public async Task<AiKnowledgeGraphSummaryVo> LoadSummaryAsync(long knowledgeId, bool graphEnabled,
        bool ontologyEnabled, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return new AiKnowledgeGraphSummaryVo(knowledgeId, graphEnabled, ontologyEnabled, 0, 0, 0, 0, 0, 0, 0);
        }

        var documentCount = Convert.ToInt32(await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == knowledgeId && a.Status == AiKnowledgeDocumentStatus.Ready)
            .CountAsync(ct));
        var states = await fsql.Select<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId)
            .ToListAsync(ct);
        var entityCount = Convert.ToInt32(await fsql.Select<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId).CountAsync(ct));
        var relationCount = Convert.ToInt32(await fsql.Select<AiKnowledgeRelation>()
            .Where(a => a.KnowledgeId == knowledgeId).CountAsync(ct));
        var assertionCount = Convert.ToInt32(await fsql.Select<AiKnowledgeOntologyAssertion>()
            .Where(a => a.KnowledgeId == knowledgeId).CountAsync(ct));

        return new AiKnowledgeGraphSummaryVo(
            knowledgeId,
            graphEnabled,
            ontologyEnabled,
            documentCount,
            states.Count(state => state.Status == AiKnowledgeCompileStatus.Ready),
            states.Count(state => state.Status == AiKnowledgeCompileStatus.Failed),
            entityCount,
            relationCount,
            assertionCount,
            states.Count(state =>
            {
                var counts = state.GetArtifactCounts();
                return counts.GraphSkipped || counts.OntologySkipped;
            }));
    }

    public async Task<IReadOnlyList<AiKnowledgeGraphEntityRow>> ListEntitiesAsync(long knowledgeId,
        string? normalizedName, int limit, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        var select = fsql.Select<AiKnowledgeEntity>().Where(a => a.KnowledgeId == knowledgeId);
        if (!string.IsNullOrWhiteSpace(normalizedName))
        {
            select = select.Where(a => a.NormalizedName == normalizedName);
        }

        var rows = await select.OrderBy(a => a.Id).Limit(ClampLimit(limit)).ToListAsync(ct);
        return rows.Select(row => new AiKnowledgeGraphEntityRow(row.Id, row.DocumentId, row.Name, row.Type,
            row.Description, row.GetAliases())).ToList();
    }

    public async Task<IReadOnlyList<AiKnowledgeGraphEdgeRow>> ListEdgesAsync(long knowledgeId,
        IReadOnlyCollection<string> normalizedNames, string? relationType, int limit,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        var names = normalizedNames.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length == 0)
        {
            return [];
        }

        // 端点先按归一化名称命中实体行集合，再取至少一端落在集合内的边：逐跳扩展无需二次回查端点。
        var endpoints = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && names.Contains(a.NormalizedName))
            .ToListAsync(ct);
        if (endpoints.Count == 0)
        {
            return [];
        }

        var endpointIds = endpoints.Select(row => row.Id).ToHashSet();
        var select = fsql.Select<AiKnowledgeRelation>()
            .Where(a => a.KnowledgeId == knowledgeId
                        && (endpointIds.Contains(a.SourceEntityId) || endpointIds.Contains(a.TargetEntityId)));
        // 关系类型为可选过滤；空值表示不过滤（归一化默认值不得当作过滤条件）。
        if (!string.IsNullOrWhiteSpace(relationType))
        {
            var normalizedRelationType = AiKnowledgeGraphNormalizer.NormalizeRelationType(relationType);
            select = select.Where(a => a.RelationType == normalizedRelationType);
        }

        var edges = await select.OrderBy(a => a.Id).Limit(ClampLimit(limit)).ToListAsync(ct);

        // 命中边的对端可能不在查询集合内（逐跳扩展的下一层）：按并集回查实体，避免漏边。
        var resolvedEndpointIds = edges.SelectMany(edge => new[] { edge.SourceEntityId, edge.TargetEntityId })
            .Concat(endpointIds)
            .Distinct()
            .ToArray();
        var endpointRows = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && resolvedEndpointIds.Contains(a.Id))
            .ToListAsync(ct);
        var endpointMap = endpointRows.ToDictionary(row => row.Id);
        var rows = new List<AiKnowledgeGraphEdgeRow>(edges.Count);
        foreach (var edge in edges)
        {
            if (!endpointMap.TryGetValue(edge.SourceEntityId, out var source)
                || !endpointMap.TryGetValue(edge.TargetEntityId, out var target))
            {
                continue;
            }
            rows.Add(new AiKnowledgeGraphEdgeRow(source.Id, source.Name, source.NormalizedName, source.Type,
                target.Id, target.Name, target.NormalizedName, target.Type,
                edge.RelationType, edge.Weight, edge.GetEvidenceChunkIds()));
        }
        return rows;
    }

    public async Task<IReadOnlyList<AiKnowledgeGraphAssertionRow>> ListAssertionsAsync(long knowledgeId, int limit,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        var rows = await fsql.Select<AiKnowledgeOntologyAssertion>()
            .Where(a => a.KnowledgeId == knowledgeId)
            .OrderBy(a => a.Id)
            .Limit(ClampLimit(limit))
            .ToListAsync(ct);
        return rows.Select(row => new AiKnowledgeGraphAssertionRow(row.Subject, row.Predicate, row.ObjectValue,
            row.GetEvidenceChunkIds())).ToList();
    }

    public async Task<AiKnowledgeGraphEvidenceBatch> LoadEvidenceAsync(long knowledgeId,
        IReadOnlyCollection<long> chunkIds, Expression<Func<AiKnowledgeBase, bool>> visibility,
        CancellationToken ct = default)
    {
        var ids = chunkIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new AiKnowledgeGraphEvidenceBatch([], 0);
        }

        // 可见性谓词由守卫构造，组装为 EXISTS 下推；不可见库、隐藏父行与空正文块一并剔除。
        // 下推表达式必须作为 Where 条件整体交给 FreeSql 翻译，不能提前编译调用。
        var chunks = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => ids.Contains(a.Id) && a.IsVisible && a.Content != "")
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeChunk>(fsql, visibility,
                chunk => chunk.KnowledgeId))
            .ToListAsync(ct);
        if (chunks.Count == 0)
        {
            return new AiKnowledgeGraphEvidenceBatch([], ids.Length);
        }

        var documentIds = chunks.Select(chunk => chunk.DocumentId).Distinct().ToArray();
        var documents = (await fsql.Select<AiKnowledgeDocument>()
                .Where(a => documentIds.Contains(a.Id) && a.Status == AiKnowledgeDocumentStatus.Ready)
                .ToListAsync(a => new { a.Id, a.FileName, a.Code }, ct))
            .ToDictionary(document => document.Id);
        var knowledgeNames = await fsql.Select<AiKnowledgeBase>().Where(a => a.Id == knowledgeId)
            .ToListAsync(a => a.Name, ct);

        var rows = chunks.Where(chunk => documents.ContainsKey(chunk.DocumentId))
            .Select(chunk => new AiKnowledgeGraphEvidenceRow(chunk.Id, chunk.DocumentId, chunk.ChunkNo,
                chunk.Content, chunk.Heading, documents[chunk.DocumentId].FileName,
                documents[chunk.DocumentId].Code, knowledgeNames.Count == 0 ? "" : knowledgeNames[0]))
            .ToList();
        return new AiKnowledgeGraphEvidenceBatch(rows, ids.Length - rows.Count);
    }

    private static int ClampLimit(int limit) => Math.Clamp(limit, 1, MaxRowsPerQuery);
}
