using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;

namespace MudAdmin.Modules.OrgSync.Persistence.Repositories;

/// <summary>同步源仓储。</summary>
public sealed class OrgSyncSourceRepository(IFreeSql fsql) : IOrgSyncSourceRepository
{
    public Task<OrgSyncSource?> GetByIdAsync(long id, CancellationToken ct = default)
        => fsql.Select<OrgSyncSource>().Where(a => a.Id == id).FirstAsync(ct);

    public Task<OrgSyncSource?> GetBySourceAsync(string source, CancellationToken ct = default)
        => fsql.Select<OrgSyncSource>().Where(a => a.Source == source).FirstAsync(ct);

    public async Task<IReadOnlyList<OrgSyncSource>> ListAsync(bool? enabledOnly = null,
        CancellationToken ct = default)
    {
        var select = fsql.Select<OrgSyncSource>()
            .WhereIf(enabledOnly == true, a => a.Enabled == OrgSyncSource.EnabledFlag)
            .OrderBy(a => a.Id);
        return await select.ToListAsync(ct);
    }

    public async Task AddAsync(OrgSyncSource entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task UpdateAsync(OrgSyncSource entity, CancellationToken ct = default)
        => await fsql.Update<OrgSyncSource>().SetSource(entity).Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);

    public async Task DeleteAsync(long id, CancellationToken ct = default)
        => await fsql.Delete<OrgSyncSource>().Where(a => a.Id == id).ExecuteAffrowsAsync(ct);
}

/// <summary>三方绑定仓储。</summary>
public sealed class OrgSyncBindingRepository(IFreeSql fsql) : IOrgSyncBindingRepository
{
    public Task<OrgSyncBinding?> GetAsync(string source, string externalType, string externalId,
        CancellationToken ct = default)
        => fsql.Select<OrgSyncBinding>()
            .Where(a => a.Source == source && a.ExternalType == externalType && a.ExternalId == externalId)
            .FirstAsync(ct);

    public async Task<IReadOnlyList<OrgSyncBinding>> ListByUnionIdsAsync(string source,
        IReadOnlyCollection<string> unionIds, CancellationToken ct = default)
    {
        var ids = unionIds as string[] ?? unionIds.ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<OrgSyncBinding>()
            .Where(a => a.Source == source && ids.Contains(a.UnionId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OrgSyncBinding>> ListBySourceAsync(string source,
        CancellationToken ct = default)
        => await fsql.Select<OrgSyncBinding>()
            .Where(a => a.Source == source && a.BindStatus == OrgSyncBinding.BoundFlag)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<OrgSyncBinding>> ListByExternalIdsAsync(string source, string externalType,
        IReadOnlyCollection<string> externalIds, CancellationToken ct = default)
    {
        var ids = externalIds as string[] ?? externalIds.ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<OrgSyncBinding>()
            .Where(a => a.Source == source && a.ExternalType == externalType && ids.Contains(a.ExternalId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OrgSyncBinding>> ListByLocalUserIdAsync(long localUserId,
        CancellationToken ct = default)
        => await fsql.Select<OrgSyncBinding>()
            .Where(a => a.LocalId == localUserId)
            .ToListAsync(ct);

    public async Task AddAsync(OrgSyncBinding entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task UpdateAsync(OrgSyncBinding entity, CancellationToken ct = default)
        => await fsql.Update<OrgSyncBinding>().SetSource(entity).Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);
}

/// <summary>运行与明细仓储。</summary>
public sealed class OrgSyncRunRepository(IFreeSql fsql) : IOrgSyncRunRepository
{
    public Task<long> AddAsync(OrgSyncRun run, CancellationToken ct = default)
        => fsql.Insert(run).ExecuteIdentityAsync(ct);

    public async Task UpdateAsync(OrgSyncRun run, CancellationToken ct = default)
        => await fsql.Update<OrgSyncRun>().SetSource(run).Where(a => a.Id == run.Id).ExecuteAffrowsAsync(ct);

    public Task<OrgSyncRun?> GetByIdAsync(long id, CancellationToken ct = default)
        => fsql.Select<OrgSyncRun>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<OrgSyncRun>> ListAsync(long? sourceId, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var select = fsql.Select<OrgSyncRun>()
            .WhereIf(sourceId.HasValue, a => a.SourceId == sourceId!.Value)
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.Id);
        return await select.Page(Math.Max(pageNum, 1), Math.Clamp(pageSize, 1, 200)).ToListAsync(ct);
    }

    public async Task AddLogsAsync(IReadOnlyCollection<OrgSyncItemLog> logs, CancellationToken ct = default)
        => await fsql.Insert(logs).ExecuteAffrowsAsync(ct);

    public async Task<IReadOnlyList<OrgSyncItemLog>> ListLogsAsync(long runId, CancellationToken ct = default)
        => await fsql.Select<OrgSyncItemLog>()
            .Where(a => a.RunId == runId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
}
