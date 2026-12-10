using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>技能包仓储；名称唯一（含逻辑删除墓碑），删除为逻辑删除。</summary>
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

    public async Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default)
    {
        var normalized = name.Trim();
        var select = fsql.Select<SysAiSkillPackage>().DisableGlobalFilter()
            .Where(a => a.Name == normalized);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListAsync(string? name, string? status,
        DateTime? beginTime, DateTime? endTime, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiSkillPackage>().OrderBy(a => a.Id);
        if (!string.IsNullOrWhiteSpace(name))
        {
            select = select.Where(a => a.Name.Contains(name.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(status) && status != "-1")
        {
            select = select.Where(a => a.Status == status.Trim());
        }
        if (beginTime.HasValue)
        {
            select = select.Where(a => a.CreateTime >= beginTime.Value);
        }
        if (endTime.HasValue)
        {
            select = select.Where(a => a.CreateTime <= endTime.Value);
        }
        return await select.ToListAsync(ct);
    }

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

    public async Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledByRefsAsync(
        IReadOnlyCollection<AiSkillPackageRef> refs, CancellationToken ct = default)
    {
        var groups = refs
            .Where(reference => reference.SkillPackageId > 0 && reference.Version > 0)
            .GroupBy(reference => reference.SkillPackageId)
            .Select(group => (Id: group.Key, Version: group.First().Version))
            .ToArray();
        if (groups.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysAiSkillPackage>()
            .Where(a => groups.Select(group => group.Id).Contains(a.Id) && a.Status == SystemConstants.Normal)
            .ToListAsync(ct);
        // 版本比对放内存：避开各方言的 (id, version) 元组谓词差异，结果集也仅为引用数量级
        return rows.Where(row => groups.Any(group => group.Id == row.Id && group.Version == row.Version))
            .OrderBy(a => a.Id)
            .ToList();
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

    public async Task<int> DeleteAsync(long id, CancellationToken ct = default)
    {
        var entity = await GetForUpdateAsync(id, ct);
        if (entity is null || entity.DelFlag == "1")
        {
            return 0;
        }
        entity.DelFlag = "1";
        return await fsql.Update<SysAiSkillPackage>()
            .SetSource(entity)
            .Where(a => a.Id == id)
            .ExecuteAffrowsAsync(ct);
    }
}
