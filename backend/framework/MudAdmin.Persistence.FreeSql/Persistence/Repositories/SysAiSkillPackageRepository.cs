using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>技能包仓储（版本行）：名称 + 版本唯一，删除为逻辑删除并记录 <c>delete_time</c>。</summary>
public sealed class SysAiSkillPackageRepository(IFreeSql fsql) : ISysAiSkillPackageRepository
{
    public async Task<SysAiSkillPackage?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkillPackage>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiSkillPackage?> GetForUpdateAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkillPackage>().Where(a => a.Id == id).ForUpdate().FirstAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillPackage>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkillPackage>()
            .Where(a => values.Contains(a.Id))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
    }

    public async Task<SysAiSkillPackage?> GetLatestByNameAsync(string name, CancellationToken ct = default)
    {
        var normalized = name.Trim();
        return await fsql.Select<SysAiSkillPackage>().DisableGlobalFilter()
            .Where(a => a.Name == normalized)
            .OrderByDescending(a => a.Version)
            .FirstAsync(ct);
    }

    public async Task<SysAiSkillPackage?> FindByNameAndSha256Async(string name, string sha256,
        CancellationToken ct = default)
    {
        var normalizedName = name.Trim();
        var fingerprint = sha256.Trim();
        return await fsql.Select<SysAiSkillPackage>()
            .Where(a => a.Name == normalizedName && a.ZipSha256 == fingerprint)
            .OrderByDescending(a => a.Version)
            .FirstAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListVersionsByNameAsync(string name,
        bool includeDeleted = false, CancellationToken ct = default)
    {
        var normalized = name.Trim();
        var select = fsql.Select<SysAiSkillPackage>().Where(a => a.Name == normalized);
        if (!includeDeleted)
        {
            select = select.Where(a => a.DelFlag == "0");
        }

        return await select.OrderByDescending(a => a.Version).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListDeletedBeforeAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default)
        => await fsql.Select<SysAiSkillPackage>().DisableGlobalFilter()
            .Where(a => a.DelFlag == "1" && a.DeleteTime != null && a.DeleteTime < cutoff
                        && a.RecycleTime == null)
            .OrderBy(a => a.DeleteTime)
            .Take(batchSize)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiSkillPackage>()
            .OrderBy(a => a.Name)
            .OrderByDescending(a => a.Version)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiSkillPackage>()
            .Where(a => a.Status == SystemConstants.Normal)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkillPackage>()
            .Where(a => values.Contains(a.Id) && a.Status == SystemConstants.Normal)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
    }

    public async Task AddAsync(SysAiSkillPackage entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiSkillPackage entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiSkillPackage>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> SoftDeleteAsync(SysAiSkillPackage entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiSkillPackage>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected > 0)
        {
            AggregateEvents.MarkSaved(entity);
        }
        return affected;
    }

    public async Task<int> MarkRecycledAsync(SysAiSkillPackage entity, CancellationToken ct = default)
    {
        // 目标行 del_flag=1，必须绕过全局过滤器，否则会被过滤成 0 行
        var affected = await fsql.Update<SysAiSkillPackage>()
            .DisableGlobalFilter()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
        if (affected > 0)
        {
            AggregateEvents.MarkSaved(entity);
        }
        return affected;
    }
}
