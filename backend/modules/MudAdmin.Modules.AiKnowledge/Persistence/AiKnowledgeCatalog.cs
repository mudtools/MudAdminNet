using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识库目录
/// </summary>
public sealed class AiKnowledgeCatalog(IFreeSql fsql, IAiModelCatalog modelCatalog) : IAiKnowledgeCatalog
{
    public async Task<IReadOnlyList<long>> FindUnavailableAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        var health = await GetHealthAsync(knowledgeIds, ct);
        return health.Where(item => !item.Exists || !item.Enabled)
            .Select(item => item.KnowledgeId)
            .Order()
            .ToArray();
    }

    public async Task<IReadOnlyList<AiKnowledgeHealth>> GetHealthAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Name, a.Status, a.EmbeddingModelKey }, ct);
        var documents = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => ids.Contains(a.KnowledgeId))
            .ToListAsync(a => new { a.KnowledgeId, a.Status, a.VectorSyncStatus }, ct);
        var models = await modelCatalog.ListAsync(rows.Select(a => a.EmbeddingModelKey).Distinct().ToArray(), ct);
        var modelMap = models.ToDictionary(a => a.ModelKey);

        return ids.Select(id =>
        {
            var row = rows.FirstOrDefault(a => a.Id == id);
            if (row is null)
            {
                return new AiKnowledgeHealth(id, "知识库不存在", false, false, false, 0, 0, 0, 0, 0);
            }

            modelMap.TryGetValue(row.EmbeddingModelKey, out var model);
            var own = documents.Where(a => a.KnowledgeId == id).ToArray();
            var failed = own.Count(a => a.Status == AiKnowledgeDocumentStatus.Failed
                                        || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);
            var syncing = own.Count(a =>
                a.Status is AiKnowledgeDocumentStatus.Pending or AiKnowledgeDocumentStatus.Processing
                || a.VectorSyncStatus is AiKnowledgeVectorSyncStatus.Pending or AiKnowledgeVectorSyncStatus.Syncing);
            return new AiKnowledgeHealth(
                id,
                row.Name,
                true,
                string.Equals(row.Status, AiKnowledgeStatus.Enabled, StringComparison.Ordinal),
                model?.Enabled == true,
                model?.Dimension ?? 0,
                own.Length,
                own.Count(a => a.Status == AiKnowledgeDocumentStatus.Ready),
                failed,
                syncing);
        }).ToArray();
    }
}
