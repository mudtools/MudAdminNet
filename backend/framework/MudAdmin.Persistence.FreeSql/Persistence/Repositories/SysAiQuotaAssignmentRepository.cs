using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 额度绑定仓储（sys_ai_quota_assignment）：关系表语义，解绑即物理删除（不保留历史行，
/// 否则唯一索引会被已删行占用，重建同组合必然撞键）。审计由操作日志承担。
/// </summary>
public sealed class SysAiQuotaAssignmentRepository(IFreeSql fsql) : ISysAiQuotaAssignmentRepository
{
    public async Task<SysAiQuotaAssignment?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiQuotaAssignment>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> ExistsAsync(string subjectType, long subjectId, string modelKey, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiQuotaAssignment>()
            .Where(a => a.SubjectType == subjectType && a.SubjectId == subjectId && a.ModelKey == modelKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }

        return await select.AnyAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, SysAiQuotaAssignment>> FindExistingAsync(string subjectType,
        IReadOnlyCollection<long> subjectIds, string modelKey, CancellationToken ct = default)
    {
        var idArray = subjectIds as long[] ?? [.. subjectIds];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, SysAiQuotaAssignment>();
        }

        var rows = await fsql.Select<SysAiQuotaAssignment>()
            .Where(a => a.SubjectType == subjectType && idArray.Contains(a.SubjectId) && a.ModelKey == modelKey)
            .ToListAsync(ct);
        return rows.ToDictionary(row => row.SubjectId);
    }

    public async Task AddAsync(SysAiQuotaAssignment entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task AddRangeAsync(IReadOnlyCollection<SysAiQuotaAssignment> entities,
        CancellationToken ct = default)
    {
        if (entities.Count == 0)
        {
            return;
        }

        var rows = entities as SysAiQuotaAssignment[] ?? [.. entities];
        await fsql.Insert(rows).ExecuteAffrowsAsync(ct);
        foreach (var entity in rows)
        {
            AggregateEvents.MarkSaved(entity);
        }
    }

    public async Task<bool> UpdateAsync(SysAiQuotaAssignment entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiQuotaAssignment>()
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
            : await fsql.Delete<SysAiQuotaAssignment>().Where(a => idArray.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, int>> CountByPolicyIdsAsync(IReadOnlyCollection<long> policyIds,
        CancellationToken ct = default)
    {
        var idArray = policyIds as long[] ?? [.. policyIds];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, int>();
        }

        var rows = await fsql.Select<SysAiQuotaAssignment>()
            .Where(a => idArray.Contains(a.PolicyId))
            .GroupBy(a => a.PolicyId)
            .ToListAsync(a => new { PolicyId = a.Key, Count = a.Count() }, ct);
        return rows.ToDictionary(row => row.PolicyId, row => row.Count);
    }
}
