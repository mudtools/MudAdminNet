using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>子智能体引用存储；复合主键即唯一约束，写操作复用调用方事务。</summary>
public sealed class AiAgentSubAgentStore(IFreeSql fsql) : IAiAgentSubAgentStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        fsql.CodeFirst.SyncStructure<AgentSubAgentRef>();
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<long>> GetSubAgentIdsAsync(long versionId, CancellationToken ct = default)
        => await fsql.Select<AgentSubAgentRef>()
            .Where(a => a.AgentVersionId == versionId)
            .OrderBy(a => a.SubAgentId)
            .ToListAsync(a => a.SubAgentId, ct);

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetSubAgentIdsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
    {
        var ids = versionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, IReadOnlyList<long>>();
        }
        var rows = await fsql.Select<AgentSubAgentRef>()
            .Where(a => ids.Contains(a.AgentVersionId))
            .OrderBy(a => a.AgentVersionId).OrderBy(a => a.SubAgentId)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.AgentVersionId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<long>)group.Select(row => row.SubAgentId).ToArray());
    }

    public async Task ReplaceRefsAsync(long versionId, IEnumerable<long> subAgentIds,
        CancellationToken ct = default)
    {
        var ids = subAgentIds.Distinct().Order().ToArray();
        await EnsureDraftAndTargetsAsync(versionId, ids, ct);
        await fsql.Delete<AgentSubAgentRef>().Where(a => a.AgentVersionId == versionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Length > 0)
        {
            await fsql.Insert(ids.Select(id => AgentSubAgentRef.Create(versionId, id)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public async Task CopyRefsAsync(long sourceVersionId, long targetVersionId,
        CancellationToken ct = default)
    {
        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == sourceVersionId || a.Id == targetVersionId)
            .ToListAsync(a => a.Id, ct);
        if (!versions.Contains(sourceVersionId) || !versions.Contains(targetVersionId))
        {
            throw new DomainException("智能体版本不存在，无法复制子智能体引用");
        }
        var ids = await GetSubAgentIdsAsync(sourceVersionId, ct);
        await EnsureDraftAndTargetsAsync(targetVersionId, ids, ct);
        await fsql.Delete<AgentSubAgentRef>().Where(a => a.AgentVersionId == targetVersionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Count > 0)
        {
            await fsql.Insert(ids.Select(id => AgentSubAgentRef.Create(targetVersionId, id)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public Task<bool> HasReferencesAsync(long subAgentId, CancellationToken ct = default)
        => fsql.Select<AgentSubAgentRef>().Where(a => a.SubAgentId == subAgentId).AnyAsync(ct);

    private async Task EnsureDraftAndTargetsAsync(long versionId, IReadOnlyList<long> subAgentIds,
        CancellationToken ct)
    {
        var isDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == versionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!isDraft)
        {
            throw new DomainException("只有草稿版本可以修改子智能体引用");
        }

        foreach (var subAgentId in subAgentIds)
        {
            var exists = await fsql.Select<SysAiAgent>()
                .Where(a => a.Id == subAgentId && a.DelFlag == "0")
                .AnyAsync(ct);
            if (!exists)
            {
                throw new DomainException("子智能体不存在或已删除，无法保存引用");
            }
        }
    }
}
