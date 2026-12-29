using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Spel;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程 SpEL 表达式分页 Handler（源 queryPageList + buildQueryWrapper）：
/// componentName/methodName/remark 模糊，methodParams/viewSpel/status 等值，默认按 id 升序。
/// </summary>
public sealed class GetFlowSpelPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowSpelPageQuery, PageResult<FlowSpelVo>>
{
    public async ValueTask<PageResult<FlowSpelVo>> Handle(GetFlowSpelPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowSpel>()
            .WhereIf(!string.IsNullOrWhiteSpace(query.ComponentName),
                a => a.ComponentName!.Contains(query.ComponentName!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.MethodName),
                a => a.MethodName!.Contains(query.MethodName!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.MethodParams), a => a.MethodParams == query.MethodParams)
            .WhereIf(!string.IsNullOrWhiteSpace(query.ViewSpel), a => a.ViewSpel == query.ViewSpel)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Remark), a => a.Remark!.Contains(query.Remark!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.ComponentName!.Contains(query.Keyword!) ||
                a.MethodName!.Contains(query.Keyword!) ||
                a.ViewSpel.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowSpel>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowSpelVo
            {
                Id = a.Id,
                ComponentName = a.ComponentName,
                MethodName = a.MethodName,
                MethodParams = a.MethodParams,
                ViewSpel = a.ViewSpel,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>流程 SpEL 表达式详情 Handler（源 queryById → selectVoById）</summary>
public sealed class GetFlowSpelQueryHandler(IFreeSql fsql) : IQueryHandler<GetFlowSpelQuery, FlowSpelVo?>
{
    public async ValueTask<FlowSpelVo?> Handle(GetFlowSpelQuery query, CancellationToken cancellationToken)
        => await fsql.Select<FlowSpel>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(a => new FlowSpelVo
            {
                Id = a.Id,
                ComponentName = a.ComponentName,
                MethodName = a.MethodName,
                MethodParams = a.MethodParams,
                ViewSpel = a.ViewSpel,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
}
