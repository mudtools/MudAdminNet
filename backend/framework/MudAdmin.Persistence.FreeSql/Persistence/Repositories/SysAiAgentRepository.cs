using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 智能体仓储。所有写操作只执行 CAS SQL，事务边界由调用方负责；
/// 发布时父聚合 Version 作为互斥哨兵，旧版归档与新版发布任一失败都会随根事务回滚。
/// </summary>
public sealed class SysAiAgentRepository(
    IFreeSql fsql,
    IAiAgentKnowledgeStore knowledgeStore,
    TimeProvider timeProvider)
    : ISysAiAgentRepository
{
    public async Task<SysAiAgent?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiAgent>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default)
        => await fsql.Select<SysAiAgent>().Where(a => a.AgentKey == agentKey).FirstAsync(ct);

    public async Task<bool> ExistsByKeyAsync(string agentKey, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiAgent>().DisableGlobalFilter().Where(a => a.AgentKey == agentKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysAiAgent entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiAgent entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysAiAgent>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.Description, entity.Description)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> DeleteAsync(SysAiAgent entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysAiAgent>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.DelFlag = "1";
        entity.Version = nextVersion;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> HasReferencingVersionsAsync(long agentId, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.AgentId == agentId && (a.Status == SysAiAgentVersion.Draft
                                               || a.Status == SysAiAgentVersion.Published))
            .AnyAsync(ct);

    public async Task<SysAiAgentVersion?> GetVersionAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiAgentVersion?> GetDraftAsync(long agentId, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.AgentId == agentId && a.Status == SysAiAgentVersion.Draft)
            .OrderByDescending(a => a.VersionNo)
            .FirstAsync(ct);

    public async Task<SysAiAgentVersion?> GetPublishedAsync(long agentId, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.AgentId == agentId && a.Status == SysAiAgentVersion.Published)
            .OrderByDescending(a => a.VersionNo)
            .FirstAsync(ct);

    public async Task<int> GetNextVersionNoAsync(long agentId, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.AgentId == agentId)
            .OrderByDescending(a => a.VersionNo)
            .Limit(1)
            .ToOneAsync(a => a.VersionNo, ct) + 1;

    public async Task AddVersionAsync(SysAiAgentVersion entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateVersionAsync(SysAiAgentVersion entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysAiAgentVersion>()
            .Set(a => a.ConfigJson, entity.ConfigJson)
            .Set(a => a.ConfigHash, entity.ConfigHash)
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion
                        && a.Status == SysAiAgentVersion.Draft)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> PublishAsync(SysAiAgent agent, SysAiAgentVersion version,
        SysAiAgentVersion? previousPublished, DateTime publishedAtUtc, CancellationToken ct = default)
    {
        var agentVersion = agent.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var agentLocked = await fsql.Update<SysAiAgent>()
            .Set(a => a.Version, agentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == agent.Id && a.Version == agentVersion)
            .ExecuteAffrowsAsync(ct);
        if (agentLocked == 0)
        {
            return false;
        }

        if (previousPublished is not null)
        {
            var previousVersion = previousPublished.Version ?? 1;
            var archived = await fsql.Update<SysAiAgentVersion>()
                .Set(a => a.Status, SysAiAgentVersion.Archived)
                .Set(a => a.Version, previousVersion + 1)
                .Set(a => a.UpdateTime, now)
                .Where(a => a.Id == previousPublished.Id && a.Version == previousVersion
                            && a.Status == SysAiAgentVersion.Published)
                .ExecuteAffrowsAsync(ct);
            if (archived == 0)
            {
                return false;
            }
            previousPublished.Version = previousVersion + 1;
            previousPublished.UpdateTime = now;
        }

        var currentVersion = version.Version ?? 1;
        var published = await fsql.Update<SysAiAgentVersion>()
            .Set(a => a.Status, SysAiAgentVersion.Published)
            .Set(a => a.ConfigJson, version.ConfigJson)
            .Set(a => a.ConfigHash, version.ConfigHash)
            .Set(a => a.PublishedAt, publishedAtUtc)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == version.Id && a.AgentId == agent.Id && a.Version == currentVersion
                        && a.Status == SysAiAgentVersion.Draft)
            .ExecuteAffrowsAsync(ct);
        if (published == 0)
        {
            return false;
        }

        agent.Version = agentVersion + 1;
        agent.UpdateTime = now;
        version.Version = currentVersion + 1;
        version.UpdateTime = now;
        AggregateEvents.MarkSaved(agent);
        AggregateEvents.MarkSaved(version);
        if (previousPublished is not null)
        {
            AggregateEvents.MarkSaved(previousPublished);
        }
        return true;
    }

    public async Task<bool> ArchiveAsync(SysAiAgent agent, SysAiAgentVersion version, CancellationToken ct = default)
    {
        var agentVersion = agent.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var agentLocked = await fsql.Update<SysAiAgent>()
            .Set(a => a.Version, agentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == agent.Id && a.Version == agentVersion)
            .ExecuteAffrowsAsync(ct);
        if (agentLocked == 0)
        {
            return false;
        }

        var currentVersion = version.Version ?? 1;
        var archived = await fsql.Update<SysAiAgentVersion>()
            .Set(a => a.Status, SysAiAgentVersion.Archived)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == version.Id && a.AgentId == agent.Id && a.Version == currentVersion
                        && a.Status == SysAiAgentVersion.Published)
            .ExecuteAffrowsAsync(ct);
        if (archived == 0)
        {
            return false;
        }

        agent.Version = agentVersion + 1;
        agent.UpdateTime = now;
        version.Version = currentVersion + 1;
        version.UpdateTime = now;
        AggregateEvents.MarkSaved(agent);
        AggregateEvents.MarkSaved(version);
        return true;
    }

    public async Task<bool> DiscardDraftAsync(SysAiAgent agent, SysAiAgentVersion version,
        CancellationToken ct = default)
    {
        var agentVersion = agent.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var agentLocked = await fsql.Update<SysAiAgent>()
            .Set(a => a.Version, agentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == agent.Id && a.Version == agentVersion)
            .ExecuteAffrowsAsync(ct);
        if (agentLocked == 0)
        {
            return false;
        }

        await ReplaceKnowledgeRefsAsync(version.Id, [], ct);
        var currentVersion = version.Version ?? 1;
        var deleted = await fsql.Delete<SysAiAgentVersion>()
            .Where(a => a.Id == version.Id && a.AgentId == agent.Id && a.Version == currentVersion
                        && a.Status == SysAiAgentVersion.Draft)
            .ExecuteAffrowsAsync(ct);
        if (deleted == 0)
        {
            return false;
        }

        agent.Version = agentVersion + 1;
        agent.UpdateTime = now;
        AggregateEvents.MarkSaved(agent);
        return true;
    }

    public async Task ReplaceKnowledgeRefsAsync(long agentVersionId, IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        var draftExists = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == agentVersionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!draftExists)
        {
            throw new DomainException("只有草稿版本可以修改知识引用");
        }
        await knowledgeStore.ReplaceAsync(agentVersionId, knowledgeIds, ct);
    }

    public Task<IReadOnlyList<long>> GetKnowledgeIdsAsync(long agentVersionId, CancellationToken ct = default)
        => knowledgeStore.GetIdsAsync(agentVersionId, ct);

    public Task<bool> IsKnowledgeReferencedAsync(long knowledgeId, CancellationToken ct = default)
        => knowledgeStore.IsReferencedAsync(knowledgeId, ct);
}
