using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 技能版本快照仓储：版本行只追加、不改写；逻辑删除与存储回收标记按行更新。
/// 版本行不继承 <see cref="LogicalDeleteEntity"/>（无全局过滤器），所有查询显式过滤 <c>DelFlag</c>。
/// </summary>
public sealed class SysAiSkillVersionRepository(IFreeSql fsql) : ISysAiSkillVersionRepository
{
    public async Task<SysAiSkillVersion?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkillVersion>().Where(a => a.Id == id && a.DelFlag == "0").FirstAsync(ct);

    public async Task<SysAiSkillVersion?> GetForUpdateAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiSkillVersion>().Where(a => a.Id == id && a.DelFlag == "0")
            .ForUpdate().FirstAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillVersion>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkillVersion>()
            .Where(a => values.Contains(a.Id) && a.DelFlag == "0")
            .OrderBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkillVersion>> GetByIdsIncludingDeletedAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiSkillVersion>()
            .Where(a => values.Contains(a.Id))
            .OrderBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<SysAiSkillVersion?> GetLatestAsync(long skillId, CancellationToken ct = default)
        => await fsql.Select<SysAiSkillVersion>()
            .Where(a => a.SkillId == skillId && a.DelFlag == "0")
            .OrderByDescending(a => a.VersionNo)
            .FirstAsync(ct);

    public async Task<int> GetNextVersionNoAsync(long skillId, CancellationToken ct = default)
    {
        var versions = await fsql.Select<SysAiSkillVersion>()
            .Where(a => a.SkillId == skillId)
            .OrderByDescending(a => a.VersionNo)
            .ToListAsync(a => a.VersionNo, ct);
        return versions.Count == 0 ? 1 : versions[0] + 1;
    }

    public async Task<IReadOnlyList<SysAiSkillVersion>> ListBySkillIdAsync(long skillId,
        CancellationToken ct = default)
        => await fsql.Select<SysAiSkillVersion>()
            .Where(a => a.SkillId == skillId && a.DelFlag == "0")
            .OrderByDescending(a => a.VersionNo)
            .ToListAsync(ct);

    public async Task<SysAiSkillVersion?> FindBySkillAndShaAsync(long skillId, string sha256,
        CancellationToken ct = default)
    {
        var fingerprint = sha256.Trim();
        return await fsql.Select<SysAiSkillVersion>()
            .Where(a => a.SkillId == skillId && a.DelFlag == "0" && a.ZipSha256 == fingerprint)
            .OrderByDescending(a => a.VersionNo)
            .FirstAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiSkillVersion>> ListDeletedBeforeAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default)
        => await fsql.Select<SysAiSkillVersion>()
            .Where(a => a.DelFlag == "1" && a.DeleteTime != null && a.DeleteTime < cutoff
                        && a.RecycleTime == null)
            .OrderBy(a => a.DeleteTime)
            .Take(batchSize)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SysAiSkillVersion>> ListEnabledLatestAsync(CancellationToken ct = default)
    {
        var commands = fsql.Select<SysAiSkill>()
            .Where(a => a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.Id, ct);
        var skillIds = await commands;
        if (skillIds.Count == 0)
        {
            return [];
        }
        var versions = await fsql.Select<SysAiSkillVersion>()
            .Where(a => skillIds.Contains(a.SkillId) && a.DelFlag == "0")
            .ToListAsync(ct);
        return versions.GroupBy(a => a.SkillId)
            .Select(group => group.OrderByDescending(a => a.VersionNo).First())
            .OrderBy(a => a.Id)
            .ToList();
    }

    public async Task<IReadOnlyList<SysAiSkillVersion>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return [];
        }
        var versions = await fsql.Select<SysAiSkillVersion>()
            .Where(a => values.Contains(a.Id) && a.DelFlag == "0")
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        if (versions.Count == 0)
        {
            return [];
        }
        var skillIds = versions.Select(a => a.SkillId).Distinct().ToArray();
        var enabledSkillIds = await fsql.Select<SysAiSkill>()
            .Where(a => skillIds.Contains(a.Id) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.Id, ct);
        var enabled = enabledSkillIds.ToHashSet();
        return versions.Where(a => enabled.Contains(a.SkillId)).ToList();
    }

    public async Task AddAsync(SysAiSkillVersion entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<int> SoftDeleteAsync(SysAiSkillVersion entity, CancellationToken ct = default)
        => await fsql.Update<SysAiSkillVersion>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);

    public async Task<int> MarkRecycledAsync(SysAiSkillVersion entity, CancellationToken ct = default)
        => await fsql.Update<SysAiSkillVersion>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
}
