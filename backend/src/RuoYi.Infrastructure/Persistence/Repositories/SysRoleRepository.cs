using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence.DataPermission;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 角色仓储实现（对应源 SysRoleMapper；数据权限列 create_dept + create_by）。
/// 关联表（sys_role_menu / sys_role_dept）随角色聚合维护，事务经 <see cref="DbSession"/> 显式传递。
/// </summary>
public sealed class SysRoleRepository(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ISysRoleRepository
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
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysRole entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.RoleName, entity.RoleName)
            .Set(a => a.RoleKey, entity.RoleKey)
            .Set(a => a.RoleSort, entity.RoleSort)
            .Set(a => a.DataScope, entity.DataScope)
            .Set(a => a.MenuCheckStrictly, entity.MenuCheckStrictly)
            .Set(a => a.DeptCheckStrictly, entity.DeptCheckStrictly)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.RoleId == entity.RoleId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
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

    public async Task ReplaceMenusAsync(long roleId, IReadOnlyCollection<long> menuIds, CancellationToken ct = default)
    {
        await DeleteMenuLinksAsync([roleId], ct);

        var rows = (menuIds as long[] ?? menuIds.ToArray())
            .Distinct()
            .Select(menuId => new SysRoleMenu { RoleId = roleId, MenuId = menuId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = session.Transaction is null ? fsql.Insert(rows) : session.Transaction.Insert(rows);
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

        var insert = session.Transaction is null ? fsql.Insert(rows) : session.Transaction.Insert(rows);
        await insert.ExecuteAffrowsAsync(ct);
    }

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

        var delete = session.Transaction is null
            ? fsql.Delete<SysRoleMenu>()
            : session.Transaction.Delete<SysRoleMenu>();
        await delete.Where(a => idArray.Contains(a.RoleId)).ExecuteAffrowsAsync(ct);
    }

    private async Task DeleteDeptLinksAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct)
    {
        var idArray = roleIds as long[] ?? roleIds.ToArray();
        if (idArray.Length == 0)
        {
            return;
        }

        var delete = session.Transaction is null
            ? fsql.Delete<SysRoleDept>()
            : session.Transaction.Delete<SysRoleDept>();
        await delete.Where(a => idArray.Contains(a.RoleId)).ExecuteAffrowsAsync(ct);
    }

    private Task<ISelect<SysRole>> ApplyPermissionsAsync(ISelect<SysRole> select, CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, PermissionKey, ct);

    private IInsert<SysRole> Insert(SysRole entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysRole> Update()
        => session.Transaction is null ? fsql.Update<SysRole>() : session.Transaction.Update<SysRole>();

    private ISelect<SysRole> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysRole>() : session.Transaction.Select<SysRole>();

    private ISelect<SysRoleMenu> ScopedSelectMenu()
        => session.Transaction is null ? fsql.Select<SysRoleMenu>() : session.Transaction.Select<SysRoleMenu>();

    private ISelect<SysRoleDept> ScopedSelectDept()
        => session.Transaction is null ? fsql.Select<SysRoleDept>() : session.Transaction.Select<SysRoleDept>();
}
