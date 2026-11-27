using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiKnowledgeCatalog(IFreeSql fsql) : IAiKnowledgeCatalog
{
    public async Task<IReadOnlyList<long>> FindUnavailableAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        var enabledIds = await fsql.Select<AiKnowledgeEntity>()
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct);
        return ids.Where(id => !enabledIds.Contains(id)).Order().ToArray();
    }
}
