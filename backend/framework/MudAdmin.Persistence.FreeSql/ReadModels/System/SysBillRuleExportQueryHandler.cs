using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>规则导出 Handler（筛选与分页一致，不分页）</summary>
public sealed class GetSysBillRuleExportQueryHandler(
    IFreeSql fsql,
    IOptions<DisplayOptions> displayOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysBillRuleExportQuery, IReadOnlyList<SysBillRuleExportVo>>
{
    public async ValueTask<IReadOnlyList<SysBillRuleExportVo>> Handle(GetSysBillRuleExportQuery query,
        CancellationToken cancellationToken)
    {
        var rules = await GetSysBillRulePageQueryHandler
            .BuildSelect(fsql, query.Keyword, query.Category, query.Status)
            .OrderBy(a => a.Sort)
            .OrderByDescending(a => a.CreateTime)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var display = displayOptions.Value;
        return rules.Select(rule =>
        {
            var (_, example) = GetSysBillRulePageQueryHandler.Describe(rule, now, display);
            return new SysBillRuleExportVo
            {
                RuleCode = rule.RuleCode,
                RuleName = rule.RuleName,
                Category = rule.Category,
                Example = example,
                UniqueFlag = rule.UniqueFlag,
                TimeZone = rule.TimeZone,
                Status = rule.Status,
                Sort = rule.Sort,
                Remark = rule.Remark,
                CreateTime = rule.CreateTime
            };
        }).ToList();
    }
}
