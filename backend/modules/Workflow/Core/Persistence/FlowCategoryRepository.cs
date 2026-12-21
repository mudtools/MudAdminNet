using System.Globalization;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程分类仓储实现
/// 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递；
/// 流程分类为全局主数据（源端无 @DataPermission），不叠加数据权限；
/// 逻辑删除改 del_flag（全局过滤器让查询自动排除已删除行）。
/// </summary>
public sealed class FlowCategoryRepository(IFreeSql fsql) : IFlowCategoryRepository
{

    public async Task<FlowCategory?> GetAsync(long categoryId, CancellationToken ct = default)
        => await fsql.Select<FlowCategory>().Where(a => a.CategoryId == categoryId).FirstAsync(ct);

    public async Task<IReadOnlyList<FlowCategory>> GetListAsync(long? categoryId, long? parentId,
        string? categoryName, CancellationToken ct = default)
        => await ScopedSelect()
            .WhereIf(categoryId.HasValue, a => a.CategoryId == categoryId!.Value)
            .WhereIf(parentId.HasValue, a => a.ParentId == parentId!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(categoryName), a => a.CategoryName.Contains(categoryName!))
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.CategoryId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowCategory>> GetDescendantsAsync(long categoryId, CancellationToken ct = default)
    {
        // 源端 find_in_set(categoryId, ancestors)：先按 LIKE 粗筛，再按祖级列表精确匹配
        var token = categoryId.ToString(CultureInfo.CurrentCulture);
        var candidates = await ScopedSelect().Where(a => a.Ancestors!.Contains(token)).ToListAsync(ct);
        return candidates.Where(a => FlowCategory.ParseAncestors(a.Ancestors).Contains(categoryId)).ToList();
    }

    public async Task<bool> ExistsByNameAsync(string categoryName, long parentId, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.CategoryName == categoryName && a.ParentId == parentId);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.CategoryId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> ExistsChildAsync(long categoryId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ParentId == categoryId).AnyAsync(ct);

    public async Task<bool> ExistsDefinitionAsync(long categoryId, CancellationToken ct = default)
    {
        var category = categoryId.ToString(CultureInfo.CurrentCulture);
        return await fsql.Select<FlowDefinition>().Where(a => a.Category == category).AnyAsync(ct);
    }

    public async Task AddAsync(FlowCategory entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(FlowCategory entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowCategory>()
            .Set(a => a.ParentId, entity.ParentId)
            .Set(a => a.Ancestors, entity.Ancestors)
            .Set(a => a.CategoryName, entity.CategoryName)
            .Set(a => a.OrderNum, entity.OrderNum)
            .Where(a => a.CategoryId == entity.CategoryId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(long categoryId, CancellationToken ct = default)
        => await fsql.Update<FlowCategory>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.CategoryId == categoryId)
            .ExecuteAffrowsAsync(ct);

    public async Task<IReadOnlyList<FlowCategory>> ListAsync(CancellationToken ct = default)
        => await ScopedSelect()
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.CategoryId)
            .ToListAsync(ct);

    public async Task<int> PurgeDeletedAsync(long parentId, string categoryName, CancellationToken ct = default)
        => await fsql.Delete<FlowCategory>().DisableGlobalFilter()
            .Where(a => a.ParentId == parentId && a.CategoryName == categoryName && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    private ISelect<FlowCategory> ScopedSelect() => fsql.Select<FlowCategory>();
}
