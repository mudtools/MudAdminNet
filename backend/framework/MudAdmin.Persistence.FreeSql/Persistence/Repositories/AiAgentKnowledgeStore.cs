using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

public sealed class AiAgentKnowledgeStore(IFreeSql fsql, IAiAgentVersionDirectory versionDirectory)
    : IAiAgentKnowledgeStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        fsql.CodeFirst.SyncStructure<AgentKnowledgeRef>();
        return Task.CompletedTask;
    }

    public async Task ReplaceAsync(long agentVersionId, IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().Order().ToArray();
        await fsql.Delete<AgentKnowledgeRef>().Where(a => a.AgentVersionId == agentVersionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Length > 0)
        {
            await fsql.Insert(ids.Select(id => AgentKnowledgeRef.Create(agentVersionId, id)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public async Task<IReadOnlyList<long>> GetIdsAsync(long agentVersionId, CancellationToken ct = default)
        => await fsql.Select<AgentKnowledgeRef>().Where(a => a.AgentVersionId == agentVersionId)
            .OrderBy(a => a.KnowledgeId).ToListAsync(a => a.KnowledgeId, ct);

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetIdsByVersionsAsync(
        IReadOnlyCollection<long> agentVersionIds, CancellationToken ct = default)
    {
        var ids = agentVersionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, IReadOnlyList<long>>();
        }
        var rows = await fsql.Select<AgentKnowledgeRef>().Where(a => ids.Contains(a.AgentVersionId))
            .OrderBy(a => a.AgentVersionId).OrderBy(a => a.KnowledgeId).ToListAsync(ct);
        return rows.GroupBy(a => a.AgentVersionId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<long>)g.Select(a => a.KnowledgeId).ToArray());
    }

    public async Task<bool> IsReferencedAsync(long knowledgeId, CancellationToken ct = default)
    {
        var referencedVersionIds = await fsql.Select<AgentKnowledgeRef>()
            .Where(a => a.KnowledgeId == knowledgeId).ToListAsync(a => a.AgentVersionId, ct);
        if (referencedVersionIds.Count == 0)
        {
            return false;
        }
        var activeVersionIds = (await versionDirectory.ListActiveVersionIdsAsync(ct)).ToHashSet();
        return referencedVersionIds.Any(activeVersionIds.Contains);
    }

    public async Task<IReadOnlyList<long>> ListVersionIdsByKnowledgeAsync(long knowledgeId,
        CancellationToken ct = default)
        => await fsql.Select<AgentKnowledgeRef>().Where(a => a.KnowledgeId == knowledgeId)
            .Distinct().ToListAsync(a => a.AgentVersionId, ct);

    public async Task<IReadOnlyList<long>> ListPublishedKnowledgeIdsAsync(CancellationToken ct = default)
    {
        var versionIds = (await versionDirectory.ListPublishedVersionIdsAsync(ct)).ToArray();
        if (versionIds.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AgentKnowledgeRef>().Where(a => versionIds.Contains(a.AgentVersionId))
            .Distinct().ToListAsync(a => a.KnowledgeId, ct);
    }

    public async Task<IReadOnlyList<long>> ListActiveKnowledgeIdsAsync(CancellationToken ct = default)
    {
        var versionIds = (await versionDirectory.ListActiveVersionIdsAsync(ct)).ToArray();
        if (versionIds.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AgentKnowledgeRef>().Where(a => versionIds.Contains(a.AgentVersionId))
            .Distinct().ToListAsync(a => a.KnowledgeId, ct);
    }
}
