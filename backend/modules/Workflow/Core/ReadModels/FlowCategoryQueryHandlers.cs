using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

// 读侧（方案 B）：查询实现位于模块读模型层，允许 ISelect→DTO 直出，不强制聚合根；
// 应用层只保留 Query 定义，因此 ORM 类型不会污染 Application。

/// <summary>
/// 流程分类读侧公共构件：查询条件（源 buildQueryWrapper：等值 + 模糊 + 四级排序）、
/// parentName 回填（替代源 @Translation(category_id_to_name)，不新建翻译类型）。
/// </summary>
internal static class FlowCategoryProjection
{
    public static ISelect<FlowCategory> Build(IFreeSql fsql, long? categoryId, long? parentId, string? categoryName,
        string? keyword = null)
        => fsql.Select<FlowCategory>()
            .WhereIf(categoryId.HasValue, a => a.CategoryId == categoryId!.Value)
            .WhereIf(parentId.HasValue, a => a.ParentId == parentId!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(categoryName), a => a.CategoryName.Contains(categoryName!))
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a => a.CategoryName.Contains(keyword!))
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.CategoryId);

    public static async Task<IReadOnlyDictionary<long, string>> LoadNameMapAsync(IFreeSql fsql, CancellationToken ct)
    {
        var rows = await fsql.Select<FlowCategory>()
            .ToListAsync(a => new { a.CategoryId, a.CategoryName }, ct);
        return rows.ToDictionary(a => a.CategoryId, a => a.CategoryName);
    }

    public static FlowCategoryVo Map(FlowCategory row, IReadOnlyDictionary<long, string> names)
        => new()
        {
            CategoryId = row.CategoryId,
            ParentId = row.ParentId,
            ParentName = names.TryGetValue(row.ParentId, out var parentName) ? parentName : null,
            Ancestors = row.Ancestors,
            CategoryName = row.CategoryName,
            OrderNum = row.OrderNum,
            CreateTime = row.CreateTime
        };

    public static async Task<IReadOnlyList<FlowCategoryVo>> LoadAsync(IFreeSql fsql, long? categoryId,
        long? parentId, string? categoryName, string? keyword, CancellationToken ct)
    {
        var rows = await Build(fsql, categoryId, parentId, categoryName, keyword).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var names = await LoadNameMapAsync(fsql, ct);
        return rows.Select(row => Map(row, names)).ToList();
    }
}

/// <summary>流程分类列表 Handler（源 queryList：扁平列表，不分页）</summary>
public sealed class GetFlowCategoryListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryListQuery, IReadOnlyList<FlowCategoryVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryVo>> Handle(GetFlowCategoryListQuery query, CancellationToken cancellationToken)
        => await FlowCategoryProjection.LoadAsync(fsql, query.CategoryId, query.ParentId, query.CategoryName,
            query.Keyword, cancellationToken);
}

/// <summary>流程分类详情 Handler（源 queryById → selectVoById）</summary>
public sealed class GetFlowCategoryQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryQuery, FlowCategoryVo?>
{
    public async ValueTask<FlowCategoryVo?> Handle(GetFlowCategoryQuery query, CancellationToken cancellationToken)
    {
        var row = await fsql.Select<FlowCategory>()
            .Where(a => a.CategoryId == query.CategoryId)
            .FirstAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var names = await FlowCategoryProjection.LoadNameMapAsync(fsql, cancellationToken);
        return FlowCategoryProjection.Map(row, names);
    }
}

/// <summary>
/// 流程分类树 Handler（源 selectCategoryTreeList → TreeBuildUtils.buildMultiRoot）：
/// 父节点不在筛选结果集中的节点作为根，逐层挂载 children。
/// </summary>
public sealed class GetFlowCategoryTreeQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryTreeQuery, IReadOnlyList<FlowCategoryTreeVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryTreeVo>> Handle(GetFlowCategoryTreeQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await FlowCategoryProjection
            .Build(fsql, query.CategoryId, query.ParentId, query.CategoryName)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var nodes = rows.Select(row => new FlowCategoryTreeVo
        {
            Id = row.CategoryId,
            ParentId = row.ParentId,
            Label = row.CategoryName,
            Weight = row.OrderNum
        }).ToList();

        var byId = nodes.ToDictionary(node => node.Id);
        var roots = new List<FlowCategoryTreeVo>();
        foreach (var node in nodes)
        {
            if (byId.TryGetValue(node.ParentId, out var parent) && !ReferenceEquals(parent, node))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }
        return roots;
    }
}

/// <summary>流程分类导出 Handler（源 export：复用列表筛选条件，导出 Excel 列见 FlowCategoryVo 标注）</summary>
public sealed class GetFlowCategoryExportQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryExportQuery, IReadOnlyList<FlowCategoryVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryVo>> Handle(GetFlowCategoryExportQuery query, CancellationToken cancellationToken)
        => await FlowCategoryProjection.LoadAsync(fsql, query.CategoryId, query.ParentId, query.CategoryName,
            query.Keyword, cancellationToken);
}
