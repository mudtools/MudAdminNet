using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 角色仓储实现（对应源 SysRoleMapper；数据权限列 create_dept + create_by）。
/// 关联表（sys_role_menu / sys_role_dept）随角色聚合维护，事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递。
/// </summary>
public sealed class SysRoleRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysRoleRepository
{
    private const string PermissionKey = "system:role:list";

    public async Task<SysRole?> GetAsync(long roleId, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.RoleId == roleId);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.FirstAsync(ct);
    }

    public async Task<IReadOnlyList<SysRole>> GetByIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.RoleId)).ToListAsync(ct);
    }

    public async Task<bool> ExistsByNameAsync(string roleName, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.RoleName == roleName);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.RoleId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> ExistsByKeyAsync(string roleKey, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.RoleKey == roleKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.RoleId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<int> PurgeDeletedAsync(string roleKey, CancellationToken ct = default)
        => await fsql.Delete<SysRole>().DisableGlobalFilter()
            .Where(a => a.RoleKey == roleKey && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    public async Task<long> CountVisibleAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var select = ScopedSelect().Where(a => idArray.Contains(a.RoleId));
        select = await ApplyPermissionsAsync(select, ct);
        return await select.CountAsync(ct);
    }

    public async Task AddAsync(SysRole entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysRole entity, CancellationToken ct = default)
    {
        // W8/B7：按 Version 乐观锁 CAS（0 行 = 版本冲突或行不存在，由调用方转 ConcurrencyConflictException）
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await Update()
            .Set(a => a.RoleName, entity.RoleName)
            .Set(a => a.RoleKey, entity.RoleKey)
            .Set(a => a.RoleSort, entity.RoleSort)
            .Set(a => a.DataScope, entity.DataScope)
            .Set(a => a.MenuCheckStrictly, entity.MenuCheckStrictly)
            .Set(a => a.DeptCheckStrictly, entity.DeptCheckStrictly)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, nextVersion)
            .Where(a => a.RoleId == entity.RoleId && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.RoleId))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetMenuIdsAsync(long roleId, CancellationToken ct = default)
        => await ScopedSelectMenu().Where(a => a.RoleId == roleId).ToListAsync(a => a.MenuId, ct);

    public async Task ReplaceMenusAsync(long roleId, string domain, IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default)
    {
        // 域真相源是 sys_menu.domain：先取该域菜单集合，再只清理本角色在该域上的关联，
        // 另一域的既有授权不受影响。
        var domainMenuIds = await fsql.Select<SysMenu>()
            .Where(a => a.Domain == domain)
            .ToListAsync(a => a.MenuId, ct);
        if (domainMenuIds.Count > 0)
        {
            await fsql.Delete<SysRoleMenu>()
                .Where(a => a.RoleId == roleId && domainMenuIds.Contains(a.MenuId))
                .ExecuteAffrowsAsync(ct);
        }

        var rows = (menuIds as long[] ?? menuIds.ToArray())
            .Distinct()
            .Select(menuId => new SysRoleMenu { RoleId = roleId, MenuId = menuId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = fsql.Insert(rows);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetDeptIdsAsync(long roleId, CancellationToken ct = default)
        => await ScopedSelectDept().Where(a => a.RoleId == roleId).ToListAsync(a => a.DeptId, ct);

    public async Task ReplaceDeptScopesAsync(long roleId, IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
    {
        await DeleteDeptLinksAsync([roleId], ct);

        var rows = (deptIds as long[] ?? deptIds.ToArray())
            .Distinct()
            .Select(deptId => new SysRoleDept { RoleId = roleId, DeptId = deptId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = fsql.Insert(rows);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<int> RemoveDeptScopesByDeptAsync(long deptId, CancellationToken ct = default)
        => await fsql.Delete<SysRoleDept>().Where(a => a.DeptId == deptId).ExecuteAffrowsAsync(ct);

    public async Task DeleteLinksAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        await DeleteMenuLinksAsync(roleIds, ct);
        await DeleteDeptLinksAsync(roleIds, ct);
    }

    private async Task DeleteMenuLinksAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return;
        }

        var delete = fsql.Delete<SysRoleMenu>();
        await delete.Where(a => idArray.Contains(a.RoleId)).ExecuteAffrowsAsync(ct);
    }

    private async Task DeleteDeptLinksAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return;
        }

        var delete = fsql.Delete<SysRoleDept>();
        await delete.Where(a => idArray.Contains(a.RoleId)).ExecuteAffrowsAsync(ct);
    }

    private Task<ISelect<SysRole>> ApplyPermissionsAsync(ISelect<SysRole> select, CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, PermissionKey, ct);

    private IInsert<SysRole> Insert(SysRole entity)
        => fsql.Insert(entity);

    private IUpdate<SysRole> Update()
        => fsql.Update<SysRole>();

    private ISelect<SysRole> ScopedSelect()
        => fsql.Select<SysRole>();

    private ISelect<SysRoleMenu> ScopedSelectMenu()
        => fsql.Select<SysRoleMenu>();

    private ISelect<SysRoleDept> ScopedSelectDept()
        => fsql.Select<SysRoleDept>();
}
