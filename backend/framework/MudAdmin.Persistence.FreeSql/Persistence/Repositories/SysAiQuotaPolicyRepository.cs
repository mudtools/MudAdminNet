using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 额度策略仓储（sys_ai_quota_policy）：物理删除，名称唯一性由用例在事务内校验，
/// 数据库唯一索引兜底并发写入。
/// </summary>
public sealed class SysAiQuotaPolicyRepository(IFreeSql fsql) : ISysAiQuotaPolicyRepository
{
    public async Task<SysAiQuotaPolicy?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiQuotaPolicy>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiQuotaPolicy>().Where(a => a.Name == name);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }

        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysAiQuotaPolicy entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiQuotaPolicy entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiQuotaPolicy>()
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
        var idArray = ids as long[] ?? [.. ids];
        return idArray.Length == 0
            ? 0
            : await fsql.Delete<SysAiQuotaPolicy>().Where(a => idArray.Contains(a.Id)).ExecuteAffrowsAsync(ct);
    }
}
