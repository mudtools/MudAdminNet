using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>敏感词规则分页 Handler：术语/别名模糊、启停等值、关键字跨列，按更新时间倒序。</summary>
public sealed class GetSysSensitiveTermRulePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysSensitiveTermRulePageQuery, PageResult<SysSensitiveTermRuleVo>>
{
    public async ValueTask<PageResult<SysSensitiveTermRuleVo>> Handle(GetSysSensitiveTermRulePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysSensitiveTermRule>()
            .WhereIf(!string.IsNullOrWhiteSpace(query.Term), a => a.Term.Contains(query.Term!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Alias), a => a.Alias.Contains(query.Alias!))
            .WhereIf(query.Enabled.HasValue, a => a.Enabled == query.Enabled!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.Term.Contains(query.Keyword!) ||
                a.Alias.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.UpdateTime).OrderByDescending(a => a.RuleId);
        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysSensitiveTermRuleVo
            {
                RuleId = a.RuleId,
                Term = a.Term,
                Alias = a.Alias,
                Enabled = a.Enabled,
                EffectiveFrom = a.EffectiveFrom,
                EffectiveTo = a.EffectiveTo,
                ExemptRoleKeys = a.ExemptRoleKeys,
                ExemptPerms = a.ExemptPerms,
                Remark = a.Remark,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime,
                Version = a.Version
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>敏感词规则详情 Handler。</summary>
public sealed class GetSysSensitiveTermRuleQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysSensitiveTermRuleQuery, SysSensitiveTermRuleVo?>
{
    public async ValueTask<SysSensitiveTermRuleVo?> Handle(GetSysSensitiveTermRuleQuery query,
        CancellationToken cancellationToken)
        => await fsql.Select<SysSensitiveTermRule>()
            .Where(a => a.RuleId == query.RuleId)
            .FirstAsync(a => new SysSensitiveTermRuleVo
            {
                RuleId = a.RuleId,
                Term = a.Term,
                Alias = a.Alias,
                Enabled = a.Enabled,
                EffectiveFrom = a.EffectiveFrom,
                EffectiveTo = a.EffectiveTo,
                ExemptRoleKeys = a.ExemptRoleKeys,
                ExemptPerms = a.ExemptPerms,
                Remark = a.Remark,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime,
                Version = a.Version
            }, cancellationToken);
}
