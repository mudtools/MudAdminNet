using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>额度策略分页 Handler：绑定引用数一次批量统计，避免逐行计数。</summary>
public sealed class GetAiQuotaPolicyPageQueryHandler(
    IFreeSql fsql,
    ISysAiQuotaAssignmentRepository assignmentRepository)
    : IQueryHandler<GetAiQuotaPolicyPageQuery, PageResult<AiQuotaPolicyVo>>
{
    public async ValueTask<PageResult<AiQuotaPolicyVo>> Handle(GetAiQuotaPolicyPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var keyword = string.IsNullOrWhiteSpace(filter.Keyword) ? null : filter.Keyword.Trim();
        var select = fsql.Select<SysAiQuotaPolicy>()
            .WhereIf(keyword is not null, a => a.Name.Contains(keyword!) || a.Remark!.Contains(keyword!));

        var total = await select.CountAsync(cancellationToken);
        var policies = await select
            .OrderBy(a => a.Name)
            .OrderBy(a => a.Id)
            .Page(Math.Max(1, filter.PageNum), Math.Clamp(filter.PageSize, 1, 200))
            .ToListAsync(cancellationToken);
        var counts = await assignmentRepository.CountByPolicyIdsAsync(
            policies.Select(policy => policy.Id).ToArray(), cancellationToken);

        var rows = policies.Select(policy => new AiQuotaPolicyVo
        {
            Id = policy.Id,
            Name = policy.Name,
            DailyCallLimit = policy.DailyCallLimit,
            DailyTokenLimit = policy.DailyTokenLimit,
            Remark = policy.Remark,
            BoundCount = counts.GetValueOrDefault(policy.Id),
            UpdateTime = policy.UpdateTime
        }).ToList();

        return PageResult.Build(rows, total);
    }
}

/// <summary>额度策略下拉 Handler：只返回绑定表单所需字段（不含计数，避免无谓统计）。</summary>
public sealed class GetAiQuotaPolicyOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetAiQuotaPolicyOptionsQuery, IReadOnlyList<AiQuotaPolicyOptionVo>>
{
    public async ValueTask<IReadOnlyList<AiQuotaPolicyOptionVo>> Handle(GetAiQuotaPolicyOptionsQuery query,
        CancellationToken cancellationToken)
        => await fsql.Select<SysAiQuotaPolicy>()
            .OrderBy(a => a.Name)
            .ToListAsync(a => new AiQuotaPolicyOptionVo(a.Id, a.Name, a.DailyCallLimit, a.DailyTokenLimit),
                cancellationToken);
}

/// <summary>额度策略详情 Handler：附带被引用数量，供编辑弹窗提示「将影响 N 个绑定」。</summary>
public sealed class GetAiQuotaPolicyQueryHandler(
    IFreeSql fsql,
    ISysAiQuotaAssignmentRepository assignmentRepository)
    : IQueryHandler<GetAiQuotaPolicyQuery, AiQuotaPolicyVo?>
{
    public async ValueTask<AiQuotaPolicyVo?> Handle(GetAiQuotaPolicyQuery query, CancellationToken cancellationToken)
    {
        var policy = await fsql.Select<SysAiQuotaPolicy>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        if (policy is null)
        {
            return null;
        }

        var counts = await assignmentRepository.CountByPolicyIdsAsync([policy.Id], cancellationToken);
        return new AiQuotaPolicyVo
        {
            Id = policy.Id,
            Name = policy.Name,
            DailyCallLimit = policy.DailyCallLimit,
            DailyTokenLimit = policy.DailyTokenLimit,
            Remark = policy.Remark,
            BoundCount = counts.GetValueOrDefault(policy.Id),
            UpdateTime = policy.UpdateTime
        };
    }
}
