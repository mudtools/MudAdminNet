using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 额度绑定读取实现（sys_ai_quota_assignment ⋈ sys_ai_quota_policy）：
/// 解析器快照与管理端分页共用同一投影，避免两处字段口径漂移。
/// <para>
/// 策略删除受引用保护，正常情况下不会出现悬空绑定；万一出现（直接改库），
/// 投影时跳过该行，使解析回落到模型默认而不是被当成「不限」。
/// </para>
/// </summary>
public sealed class AiQuotaStore(IFreeSql fsql) : IAiQuotaStore
{
    public async Task<PageResult<AiQuotaEntry>> ListAsync(AiQuotaQueryFilter filter, CancellationToken ct = default)
    {
        var keyword = string.IsNullOrWhiteSpace(filter.Keyword) ? null : filter.Keyword.Trim();
        // 策略名/备注的关键字命中先解析为策略 ID，保证分页在库侧完成（不做内存过滤）
        var keywordPolicyIds = keyword is null
            ? null
            : await fsql.Select<SysAiQuotaPolicy>()
                .Where(p => p.Name.Contains(keyword) || p.Remark!.Contains(keyword))
                .ToListAsync(p => p.Id, ct);

        var select = fsql.Select<SysAiQuotaAssignment>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.SubjectType), a => a.SubjectType == filter.SubjectType)
            .WhereIf(filter.SubjectId.HasValue, a => a.SubjectId == filter.SubjectId!.Value)
            .WhereIf(filter.PolicyId.HasValue, a => a.PolicyId == filter.PolicyId!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(filter.ModelKey), a => a.ModelKey == filter.ModelKey)
            .WhereIf(keyword is not null,
                a => a.ModelKey.Contains(keyword!) || keywordPolicyIds!.Contains(a.PolicyId));

        var total = await select.CountAsync(ct);
        var assignments = await select
            .OrderBy(a => a.SubjectType)
            .OrderBy(a => a.SubjectId)
            .OrderBy(a => a.ModelKey)
            .OrderBy(a => a.Id)
            .Page(Math.Max(1, filter.PageNum), Math.Clamp(filter.PageSize, 1, 200))
            .ToListAsync(ct);

        var entries = await ToEntriesAsync(assignments, ct);
        return PageResult.Build(entries, total);
    }

    public async Task<IReadOnlyList<AiQuotaEntry>> ListAllAsync(CancellationToken ct = default)
    {
        var assignments = await fsql.Select<SysAiQuotaAssignment>()
            .OrderBy(a => a.SubjectType)
            .OrderBy(a => a.SubjectId)
            .OrderBy(a => a.ModelKey)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        return await ToEntriesAsync(assignments, ct);
    }

    public async Task<AiQuotaEntry?> GetAsync(long id, CancellationToken ct = default)
    {
        var assignment = await fsql.Select<SysAiQuotaAssignment>().Where(a => a.Id == id).FirstAsync(ct);
        if (assignment is null)
        {
            return null;
        }

        var entries = await ToEntriesAsync([assignment], ct);
        return entries.Count == 0 ? null : entries[0];
    }

    /// <summary>批量补齐策略字段（一次查询，避免逐行回查策略表）。</summary>
    private async Task<List<AiQuotaEntry>> ToEntriesAsync(IReadOnlyCollection<SysAiQuotaAssignment> assignments,
        CancellationToken ct)
    {
        if (assignments.Count == 0)
        {
            return [];
        }

        var policyIds = assignments.Select(a => a.PolicyId).Distinct().ToArray();
        var policies = await fsql.Select<SysAiQuotaPolicy>()
            .Where(p => policyIds.Contains(p.Id))
            .ToListAsync(ct);
        var policyMap = policies.ToDictionary(p => p.Id);

        var entries = new List<AiQuotaEntry>(assignments.Count);
        foreach (var assignment in assignments)
        {
            if (!policyMap.TryGetValue(assignment.PolicyId, out var policy))
            {
                continue;
            }

            entries.Add(new AiQuotaEntry(
                assignment.Id,
                assignment.PolicyId,
                policy.Name,
                policy.DailyCallLimit,
                policy.DailyTokenLimit,
                policy.Remark,
                assignment.SubjectType,
                assignment.SubjectId,
                assignment.ModelKey,
                assignment.UpdateTime));
        }

        return entries;
    }
}
