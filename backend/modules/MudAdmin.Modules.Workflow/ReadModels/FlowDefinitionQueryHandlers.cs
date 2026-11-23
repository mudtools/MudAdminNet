using System.Globalization;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程定义读侧公共构件：分类筛选展开（源 selectCategoryIdsByParentId：自身 + find_in_set 后代）、
/// 已发布/未发布状态过滤（源 queryList / unPublishList）。
/// </summary>
internal static class FlowDefinitionProjection
{
    public static FlowDefinitionVo Map(FlowDefinition definition) => new()
    {
        Id = definition.Id,
        CreateTime = definition.CreateTime,
        UpdateTime = definition.UpdateTime,
        DelFlag = definition.DelFlag,
        FlowCode = definition.FlowCode,
        FlowName = definition.FlowName,
        Category = definition.Category,
        Version = definition.Version,
        IsPublish = definition.IsPublish,
        FormCustom = definition.FormCustom,
        FormPath = definition.FormPath,
        ActivityStatus = definition.ActivityStatus,
        ListenerType = definition.ListenerType,
        ListenerPath = definition.ListenerPath,
        Ext = definition.Ext
    };

    /// <summary>分类及其全部后代分类 id（字符串形式，用于 flow_definition.category 过滤）</summary>
    public static async Task<IReadOnlyList<string>> ExpandCategoryIdsAsync(IFreeSql fsql, long categoryId,
        CancellationToken ct)
    {
        var token = categoryId.ToString(CultureInfo.CurrentCulture);
        var rows = await fsql.Select<FlowCategory>()
            .Where(a => a.CategoryId == categoryId || a.Ancestors!.Contains(token))
            .ToListAsync(a => new { a.CategoryId, a.Ancestors }, ct);

        var ids = new List<long> { categoryId };
        foreach (var row in rows)
        {
            if (row.CategoryId != categoryId && FlowCategory.ParseAncestors(row.Ancestors).Contains(categoryId))
            {
                ids.Add(row.CategoryId);
            }
        }
        return ids.Distinct().Select(id => id.ToString(CultureInfo.CurrentCulture)).ToList();
    }

    public static ISelect<FlowDefinition> Alive(IFreeSql fsql)
        => fsql.Select<FlowDefinition>().Where(a => a.DelFlag == null || a.DelFlag != "1");
}

/// <summary>
/// 流程定义分页 Handler（源 queryList / unPublishList）：
/// flowCode/flowName 模糊、分类按祖先链展开、已发布固定 1 / 未发布固定 (0,9)、创建时间倒序。
/// </summary>
public sealed class GetFlowDefinitionPageQueryHandler(IFreeSql fsql)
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
        return PageResult.Build(rows.Select(FlowDefinitionProjection.Map).ToList(), total);
    }
}

/// <summary>流程定义详情 Handler（源 GET /workflow/definition/{id}）</summary>
public sealed class GetFlowDefinitionQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowDefinitionQuery, FlowDefinitionVo?>
{
    public async ValueTask<FlowDefinitionVo?> Handle(GetFlowDefinitionQuery query, CancellationToken cancellationToken)
    {
        var definition = await FlowDefinitionProjection.Alive(fsql)
            .Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        return definition is null ? null : FlowDefinitionProjection.Map(definition);
    }
}

/// <summary>同一 flowCode 的历史版本 Handler（前端"历史版本"下拉，创建时间倒序）</summary>
public sealed class GetFlowDefinitionHistoryQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowDefinitionHistoryQuery, IReadOnlyList<FlowDefinitionVo>>
{
    public async ValueTask<IReadOnlyList<FlowDefinitionVo>> Handle(GetFlowDefinitionHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await FlowDefinitionProjection.Alive(fsql)
            .Where(a => a.FlowCode == query.FlowCode)
            .OrderByDescending(a => a.CreateTime)
            .ToListAsync(cancellationToken);
        return rows.Select(FlowDefinitionProjection.Map).ToList();
    }
}

/// <summary>
/// 流程定义 JSON Handler（源 exportJson / queryDesign）：定义 + 节点 + 跳转组装为 DefJson，
/// 导出时 isPublish 置空（源 exportJson 显式 setIsPublish(null)）。
/// </summary>
public sealed class GetFlowDefinitionJsonQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowDefinitionJsonQuery, string>
{
    public async ValueTask<string> Handle(GetFlowDefinitionJsonQuery query, CancellationToken cancellationToken)
    {
        var definition = await FlowDefinitionProjection.Alive(fsql)
                             .Where(a => a.Id == query.Id)
                             .FirstAsync(cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definition.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definition.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var defJson = FlowDefinitionJson.FromEntities(definition, nodes, skips);
        defJson.IsPublish = null;
        return FlowDefinitionJson.Serialize(defJson);
    }
}
