using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 额度配置仓储实现（sys_ai_quota；逻辑删除由 del_flag 全局过滤器承载）。
/// </summary>
public sealed class SysAiQuotaRepository(IFreeSql fsql) : ISysAiQuotaRepository
{
    public async Task<SysAiQuota?> GetAsync(long id, CancellationToken ct = default)
    {
        return await ScopedSelect().Where(a => a.Id == id).FirstAsync(ct);
    }

    public async Task<SysAiQuota?> FindAsync(string targetType, long targetId, string modelKey,
        CancellationToken ct = default)
    {
        return await ScopedSelect()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId && a.ModelKey == modelKey)
            .FirstAsync(ct);
    }

    public async Task<bool> ExistsAsync(string targetType, long targetId, string modelKey, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId && a.ModelKey == modelKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }

        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysAiQuota entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiQuota entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiQuota>()
            .SetSource(entity)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<SysAiQuota>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private ISelect<SysAiQuota> ScopedSelect() => fsql.Select<SysAiQuota>();
}
