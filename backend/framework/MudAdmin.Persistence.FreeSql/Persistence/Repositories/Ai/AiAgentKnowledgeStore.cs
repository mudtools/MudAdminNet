using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.AI;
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

    public async Task<IReadOnlyDictionary<long, AiKnowledgeReferenceSummary>> GetReferenceSummariesAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, AiKnowledgeReferenceSummary>();
        }

        // 一次 join 读取全部版本状态；停用智能体的版本同样计入，避免重新启用后出现"未绑定却删不掉/静默失效"。
        var rows = await fsql.Select<AgentKnowledgeRef, SysAiAgentVersion, SysAiAgent>()
            .InnerJoin((reference, version, agent) => reference.AgentVersionId == version.Id)
            .InnerJoin((reference, version, agent) => version.AgentId == agent.Id)
            .Where((reference, version, agent) => ids.Contains(reference.KnowledgeId))
            .ToListAsync((reference, version, agent) => new ReferenceRow(
                reference.KnowledgeId, agent.Id, agent.AgentKey, agent.Name, version.Id, version.VersionNo,
                version.Status), ct);

        return ids.ToDictionary(id => id, id => BuildSummary(id, rows.Where(row => row.KnowledgeId == id)));
    }

    private static AiKnowledgeReferenceSummary BuildSummary(long knowledgeId, IEnumerable<ReferenceRow> rows)
    {
        var list = rows.DistinctBy(row => row.AgentVersionId).ToArray();
        var draft = list.Where(row => row.Status == SysAiAgentVersion.Draft).ToArray();
        var published = list.Where(row => row.Status == SysAiAgentVersion.Published).ToArray();
        var archived = list.Where(row => row.Status == SysAiAgentVersion.Archived).ToArray();
        return new AiKnowledgeReferenceSummary(knowledgeId, draft.Length, published.Length, archived.Length,
            ToReferences(published), ToReferences(draft), ToReferences(archived));
    }

    private static AiAgentVersionReference[] ToReferences(IEnumerable<ReferenceRow> rows)
        => rows.OrderBy(row => row.AgentKey, StringComparer.Ordinal)
            .ThenBy(row => row.VersionNo)
            .Take(10)
            .Select(row => new AiAgentVersionReference(row.AgentId, row.AgentKey, row.AgentName,
                row.AgentVersionId, row.VersionNo, row.Status))
            .ToArray();

    private sealed record ReferenceRow(long KnowledgeId, long AgentId, string AgentKey, string AgentName,
        long AgentVersionId, int VersionNo, string Status);
}
