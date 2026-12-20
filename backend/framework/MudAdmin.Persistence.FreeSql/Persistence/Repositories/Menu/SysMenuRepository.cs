using FreeSql;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 菜单仓储实现：sys_menu 无 del_flag（物理删除）。
/// 角色授权关联（sys_role_menu）的级联清理由用例显式调用 <see cref="DeleteRoleLinksAsync"/>。
/// </summary>
public sealed class SysMenuRepository(IFreeSql fsql) : ISysMenuRepository
{
    public async Task<SysMenu?> GetAsync(long menuId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.MenuId == menuId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysMenu>> GetByIdsAsync(IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default)
    {
        var idArray = menuIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.MenuId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysMenu>> GetByBusinessAppAsync(long businessAppId,
        CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.BusinessAppId == businessAppId).ToListAsync(ct);

    public async Task<IReadOnlyList<SysMenu>> GetByParentIdAsync(long parentId,
        CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ParentId == parentId).ToListAsync(ct);

    public async Task<bool> ExistsByNameAsync(string menuName, long parentId, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.MenuName == menuName && a.ParentId == parentId);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.MenuId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysMenu entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysMenu entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.MenuName, entity.MenuName)
            .Set(a => a.ParentId, entity.ParentId)
            .Set(a => a.OrderNum, entity.OrderNum)
            .Set(a => a.Path, entity.Path)
            .Set(a => a.Component, entity.Component)
            .Set(a => a.QueryParam, entity.QueryParam)
            .Set(a => a.IsFrame, entity.IsFrame)
            .Set(a => a.IsCache, entity.IsCache)
            .Set(a => a.MenuType, entity.MenuType)
            .Set(a => a.Visible, entity.Visible)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Perms, entity.Perms)
            .Set(a => a.Icon, entity.Icon)
            .Set(a => a.ActiveMenu, entity.ActiveMenu)
            .Set(a => a.Ext, entity.Ext)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Domain, entity.Domain)
            .Set(a => a.BusinessAppId, entity.BusinessAppId)
            .Set(a => a.Mobile, entity.Mobile)
            .Where(a => a.MenuId == entity.MenuId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default)
    {
        var idArray = menuIds.Normalize();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Delete().Where(a => idArray.Contains(a.MenuId)).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteRoleLinksAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default)
    {
        var idArray = menuIds.Normalize();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var delete = fsql.Delete<SysRoleMenu>();
        return await delete.Where(a => idArray.Contains(a.MenuId)).ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlySet<string>> ListPermissionsAsync(CancellationToken ct = default)
    {
        var rows = await ScopedSelect()
            .Where(a => a.Status == SystemConstants.Normal && a.Perms != null && a.Perms != "")
            .ToListAsync(a => new { a.Perms }, ct);
        return rows
            .Select(row => row.Perms!)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.Ordinal);
    }

    private IInsert<SysMenu> Insert(SysMenu entity)
        => fsql.Insert(entity);

    private IUpdate<SysMenu> Update()
        => fsql.Update<SysMenu>();

    private IDelete<SysMenu> Delete()
        => fsql.Delete<SysMenu>();

    private ISelect<SysMenu> ScopedSelect()
        => fsql.Select<SysMenu>();
}
