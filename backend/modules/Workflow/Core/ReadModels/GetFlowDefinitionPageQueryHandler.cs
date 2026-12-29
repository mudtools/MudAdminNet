using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程定义分页 Handler（源 queryList / unPublishList）：
/// flowCode/flowName 模糊、分类按祖先链展开、已发布固定 1 / 未发布固定 (0,9)、创建时间倒序。
/// </summary>
public sealed class GetFlowDefinitionPageQueryHandler(IFreeSql fsql, ILogger<GetFlowDefinitionPageQueryHandler> logger)
    : IQueryHandler<GetFlowDefinitionPageQuery, PageResult<FlowDefinitionVo>>
{
    public async ValueTask<PageResult<FlowDefinitionVo>> Handle(GetFlowDefinitionPageQuery query, CancellationToken cancellationToken)
    {
        var select = FlowDefinitionProjection.Alive(fsql);

        select = query.UnpublishedOnly
            ? select.Where(a => a.IsPublish == WorkflowPublishStatus.Unpublished
                                || a.IsPublish == WorkflowPublishStatus.Expired)
            : select.Where(a => a.IsPublish == WorkflowPublishStatus.Published);

        if (!string.IsNullOrWhiteSpace(query.FlowCode))
        {
            select = select.Where(a => a.FlowCode.Contains(query.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(query.FlowName))
        {
            select = select.Where(a => a.FlowName.Contains(query.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            select = select.Where(a =>
                a.FlowCode.Contains(query.Keyword!) ||
                a.FlowName.Contains(query.Keyword!));
        }
        if (!string.IsNullOrWhiteSpace(query.Category) && long.TryParse(query.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where(a => a.Category != null && categoryIds.Contains(a.Category));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.CreateTime);
        foreach (var order in OrderByMapper.Map<FlowDefinition>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        var bindings = await FlowDefinitionProjection.LoadDefaultBindingsAsync(fsql,
            rows.Select(row => row.Id).ToList(), logger, cancellationToken);
        return PageResult.Build(
            rows.Select(row => FlowDefinitionProjection.Map(row, bindings.GetValueOrDefault(row.Id))).ToList(), total);
    }
}
