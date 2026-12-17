using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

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
