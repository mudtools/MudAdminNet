using System.Globalization;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>表单分类仓储实现：全局主数据，逻辑删除走 del_flag。</summary>
public sealed class FlowFormCategoryRepository(IFreeSql fsql) : IFlowFormCategoryRepository
{
    public async Task<FlowFormCategory?> GetAsync(long categoryId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.CategoryId == categoryId).FirstAsync(ct);

    public async Task<IReadOnlyList<FlowFormCategory>> GetAllAsync(CancellationToken ct = default)
        => await ScopedSelect()
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.CategoryId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowFormCategory>> GetDescendantsAsync(long categoryId, CancellationToken ct = default)
    {
        var token = categoryId.ToString(CultureInfo.InvariantCulture);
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

    public async Task<bool> ExistsFormAsync(long categoryId, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.CategoryId == categoryId && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);

    public async Task AddAsync(FlowFormCategory entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(FlowFormCategory entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowFormCategory>()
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
        => await fsql.Update<FlowFormCategory>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.CategoryId == categoryId)
            .ExecuteAffrowsAsync(ct);

    private ISelect<FlowFormCategory> ScopedSelect()
        => fsql.Select<FlowFormCategory>().Where(a => a.DelFlag == null || a.DelFlag != "1");
}
