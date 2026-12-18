using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 业务敏感词规则仓储实现。系统配置类数据不叠加数据权限；更新按 Version 乐观锁 CAS；
/// 规则只停用不删除。
/// </summary>
public sealed class SysSensitiveTermRuleRepository(IFreeSql fsql, TimeProvider timeProvider)
    : ISysSensitiveTermRuleRepository
{
    public async Task<SysSensitiveTermRule?> GetAsync(long ruleId, CancellationToken ct = default)
        => await fsql.Select<SysSensitiveTermRule>().Where(a => a.RuleId == ruleId).FirstAsync(ct);

    public async Task<bool> ExistsTermAsync(string term, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysSensitiveTermRule>().Where(a => a.Term == term);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.RuleId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> ExistsAliasAsync(string aliasValue, long? excludeId = null,
        CancellationToken cancellationToken = default)
    {
        var select = fsql.Select<SysSensitiveTermRule>().Where(a => a.Alias == aliasValue);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.RuleId != excludeId.Value);
        }
        return await select.AnyAsync(cancellationToken);
    }

    public async Task<bool> ExistsTermOrAliasAsync(string value, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysSensitiveTermRule>().Where(a => a.Term == value || a.Alias == value);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.RuleId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysSensitiveTermRule entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysSensitiveTermRule entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysSensitiveTermRule>()
            .Set(a => a.Term, entity.Term)
            .Set(a => a.Alias, entity.Alias)
            .Set(a => a.Enabled, entity.Enabled)
            .Set(a => a.EffectiveFrom, entity.EffectiveFrom)
            .Set(a => a.EffectiveTo, entity.EffectiveTo)
            .Set(a => a.ExemptRoleKeys, entity.ExemptRoleKeys)
            .Set(a => a.ExemptPerms, entity.ExemptPerms)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.RuleId == entity.RuleId && a.Version == currentVersion)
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
}
