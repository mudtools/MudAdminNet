using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>业务敏感词规则只读端口实现（全量快照，含停用；供宿主缓存）。</summary>
public sealed class SensitiveTermRuleReader(IFreeSql fsql) : ISensitiveTermRuleReader
{
    public async Task<IReadOnlyList<SensitiveTermRuleSnapshot>> ListAllAsync(CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysSensitiveTermRule>()
            .OrderBy(a => a.RuleId)
            .ToListAsync(a => new
            {
                a.RuleId,
                a.Term,
                a.Alias,
                a.Enabled,
                a.EffectiveFrom,
                a.EffectiveTo,
                a.ExemptRoleKeys,
                a.ExemptPerms
            }, ct);

        return rows.Select(row => new SensitiveTermRuleSnapshot(row.RuleId, row.Term, row.Alias, row.Enabled,
            row.EffectiveFrom, row.EffectiveTo, row.ExemptRoleKeys, row.ExemptPerms)).ToArray();
    }
}
