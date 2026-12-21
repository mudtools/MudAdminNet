using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>技能资产仓储：名称全局唯一（含墓碑），删除为逻辑删除并记录 <c>delete_time</c>。</summary>
public sealed class SysAiSkillRepository(IFreeSql fsql) : ISysAiSkillRepository
{
    public async Task<SysAiSkill?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkill>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiSkill?> GetForUpdateAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkill>().Where(a => a.Id == id).ForUpdate().FirstAsync(ct);

    public async Task<SysAiSkill?> GetByNameAsync(string name, bool includeDeleted = false,
        CancellationToken ct = default)
    {
        var normalized = name.Trim();
        var select = fsql.Select<SysAiSkill>();
        if (includeDeleted)
        {
            select = select.DisableGlobalFilter();
        }
        return await select.Where(a => a.Name == normalized).FirstAsync(ct);
    }

    public async Task<bool> ExistsByNameAsync(string name, CancellationToken ct = default)
    {
        var normalized = name.Trim();
        return await fsql.Select<SysAiSkill>().DisableGlobalFilter()
            .Where(a => a.Name == normalized).AnyAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkill>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkill>().Where(a => values.Contains(a.Id))
            .OrderBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkill>> GetByIdsIncludingDeletedAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkill>().DisableGlobalFilter()
            .Where(a => values.Contains(a.Id)).OrderBy(a => a.Id).ToListAsync(ct);
    }

    public async Task AddAsync(SysAiSkill entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiSkill entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiSkill>()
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

    public async Task<int> SoftDeleteAsync(SysAiSkill entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiSkill>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected > 0)
        {
            AggregateEvents.MarkSaved(entity);
        }
        return affected;
    }

    public Task<int> SoftDeleteVersionsAsync(long skillId, DateTime deletedAt, CancellationToken ct = default)
        => fsql.Update<SysAiSkillVersion>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.DeleteTime, deletedAt)
            .Where(a => a.SkillId == skillId && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
}
