using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>计数器视图 Handler（无流水段的规则返回 null）</summary>
public sealed class GetSysBillRuleSequenceQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysBillRuleSequenceQuery, SysBillRuleSequenceVo?>
{
    public async ValueTask<SysBillRuleSequenceVo?> Handle(GetSysBillRuleSequenceQuery query,
        CancellationToken cancellationToken)
    {
        var rule = await fsql.Select<SysBillRule>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (rule is null)
        {
            return null;
        }

        var template = rule.Template;
        if (!template.HasSerial)
        {
            return null;
        }

        var sequence = await fsql.Select<SysBillRuleSequence>()
            .Where(a => a.RuleId == rule.Id)
            .FirstAsync(cancellationToken);
        return new SysBillRuleSequenceVo
        {
            RuleId = rule.Id,
            RuleCode = rule.RuleCode,
            RuleName = rule.RuleName,
            SerialWidth = template.SerialWidth,
            Start = template.Start,
            Step = template.Step,
            CurrentValue = sequence?.CurrentValue ?? template.Start - template.Step,
            CurrentPeriod = sequence?.CurrentPeriod,
            MaxSerial = template.MaxSerial,
            LastIssuedTime = sequence?.UpdateTime
        };
    }
}
