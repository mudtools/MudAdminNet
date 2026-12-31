using FreeSql;

using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译产物写入：按文档删除并插入结构树/页索引/Wiki/图谱/本体/Claim。
/// 关系端点以实体名引用，在实体行落库后解析为主键；调用方负责先完成状态行 fencing。
/// </summary>
public sealed class AiKnowledgeCompileArtifactWriter(IFreeSql fsql)
{
    private const int InsertBatchSize = 200;

    /// <summary>
    /// 按「知识库 + 文档」删除产物：带上库主键既走得到库级索引，也避免仅按文档号误删同名跨库行的歧义。
    /// </summary>
    public async Task DeleteArtifactsAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        await fsql.Delete<AiKnowledgeStructureNode>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgePageIndex>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeWiki>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeRelation>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeOntologyAssertion>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeClaim>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
    }

    public async Task InsertArtifactsAsync(IReadOnlyList<AiKnowledgeStructureNode> nodes,
        IReadOnlyList<AiKnowledgePageIndex> pages, IReadOnlyList<AiKnowledgeWiki> wiki,
        AiKnowledgeGraphArtifacts? graph, long knowledgeId, long documentId, CancellationToken ct = default)
    {
        await InsertBatchAsync(nodes, ct);
        await InsertBatchAsync(pages, ct);
        await InsertBatchAsync(wiki, ct);
        if (graph is null)
        {
            return;
        }

        if (graph.Entities.Count > 0)
        {
            await InsertBatchAsync(graph.Entities, ct);
        }
        var relations = await ResolveRelationsAsync(graph, knowledgeId, documentId, ct);
        if (relations.Count > 0)
        {
            await InsertBatchAsync(relations, ct);
        }
        if (graph.Assertions.Count > 0)
        {
            await InsertBatchAsync(graph.Assertions, ct);
        }
    }

    public async Task<IReadOnlyList<AiKnowledgeRelation>> ResolveRelationsAsync(AiKnowledgeGraphArtifacts graph,
        long knowledgeId, long documentId, CancellationToken ct = default)
    {
        if (graph.Relations.Count == 0 || graph.Entities.Count == 0)
        {
            return [];
        }

        var inserted = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId)
            .ToListAsync(a => new { a.Id, a.NormalizedName, a.Type }, ct);
        var idByKey = inserted
            .GroupBy(row => (row.NormalizedName, row.Type))
            .ToDictionary(group => group.Key, group => group.First().Id);

        var relations = new List<AiKnowledgeRelation>(graph.Relations.Count);
        foreach (var raw in graph.Relations)
        {
            var sourceKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.SourceName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.SourceType));
            var targetKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.TargetName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.TargetType));
            if (!idByKey.TryGetValue(sourceKey, out var sourceId) || !idByKey.TryGetValue(targetKey, out var targetId)
                || sourceId == targetId)
            {
                continue;
            }
            relations.Add(AiKnowledgeRelation.Create(knowledgeId, documentId, sourceId, targetId,
                raw.RelationType, raw.Weight, raw.EvidenceChunkIds));
        }
        return relations;
    }

    public async Task InsertClaimsAsync(IReadOnlyList<AiKnowledgeClaim>? claims, CancellationToken ct = default)
    {
        if (claims is { Count: > 0 })
        {
            await InsertBatchAsync(claims, ct);
        }
    }

    private async Task InsertBatchAsync<T>(IReadOnlyList<T> rows, CancellationToken ct)
        where T : class
    {
        for (var offset = 0; offset < rows.Count; offset += InsertBatchSize)
        {
            var take = Math.Min(InsertBatchSize, rows.Count - offset);
            await fsql.Insert<T>(rows.Skip(offset).Take(take).ToList()).ExecuteAffrowsAsync(ct);
        }
    }
}
