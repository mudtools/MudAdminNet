using FreeSql;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 菜单读侧实现：写用例的存在性/冲突判定 + 角色菜单勾选集合。
/// 与源端一致：均为无数据权限的普通查询（菜单表不参与数据范围过滤）。
/// </summary>
public sealed class SysMenuReader(IFreeSql fsql) : ISysMenuReader
{
    public async Task<long> CountChildrenAsync(long menuId, CancellationToken ct = default)
        => await Select().Where(a => a.ParentId == menuId).CountAsync(ct);

    public async Task<long> CountInDomainAsync(string domain, IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default)
    {
        var idArray = menuIds as long[] ?? menuIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        // 全局 DelFlag 过滤器已排除已删除菜单；域条件同时拦截跨域提交
        return await Select().Where(a => idArray.Contains(a.MenuId) && a.Domain == domain).CountAsync(ct);
    }

    public async Task<long> CountChildrenOutsideAsync(IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default)
    {
        var idArray = menuIds as long[] ?? menuIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Select()
            .Where(a => idArray.Contains(a.ParentId) && !idArray.Contains(a.MenuId))
            .CountAsync(ct);
    }

    public async Task<bool> ExistsRoleAssignmentAsync(long menuId, CancellationToken ct = default)
    {
        var select = fsql.Select<SysRoleMenu>();
        return await select.Where(a => a.MenuId == menuId).AnyAsync(ct);
    }

    public async Task<long> CountBusinessAppMenusAsync(long businessAppId, bool usableOnly,
        CancellationToken ct = default)
    {
        var select = Select()
            .Where(a => a.BusinessAppId == businessAppId
                        && (a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu));
        if (usableOnly)
        {
            select = select.Where(a => a.Status == SystemConstants.Normal && a.Domain == SysMenuDomains.Biz);
        }
        return await select.CountAsync(ct);
    }

    public async Task<bool> HasValidBusinessAppEntryAsync(long businessAppId, CancellationToken ct = default)
    {
        var menus = await Select()
            .Where(a => a.Status == SystemConstants.Normal && a.Domain == SysMenuDomains.Biz)
            .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
            .ToListAsync(ct);
        return SysBusinessAppEntryResolver.Resolve(menus, businessAppId).Count > 0;
    }

    public async Task<IReadOnlyList<SysMenuRouteCandidate>> GetRouteCandidatesAsync(CancellationToken ct = default)
        => await Select()
            .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
            .ToListAsync(a => new SysMenuRouteCandidate(a.MenuId, a.ParentId, a.Path, a.MenuType, a.IsFrame,
                a.MenuName), ct);

    public async Task<IReadOnlyList<long>> GetRoleMenuIdsAsync(long roleId, bool menuCheckStrictly, string? domain,
        CancellationToken ct = default)
    {
        // 源 SQL：sys_menu ⟕ sys_role_menu ⟕ sys_role，且角色状态正常
        var roleStatus = await fsql.Select<SysRole>()
            .Where(a => a.RoleId == roleId)
            .ToOneAsync(a => a.Status, ct);
        if (roleStatus != SystemConstants.Normal)
        {
            return [];
        }

        var linkSelect = fsql.Select<SysRoleMenu>();
        var menuIds = await linkSelect.Where(a => a.RoleId == roleId).ToListAsync(a => a.MenuId, ct);
        if (menuIds.Count == 0)
        {
            return [];
        }

        var rows = await Select()
            .Where(a => menuIds.Contains(a.MenuId))
            .WhereIf(!string.IsNullOrEmpty(domain), a => a.Domain == domain)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(a => new { a.MenuId, a.ParentId }, ct);

        HashSet<long> parentIds = menuCheckStrictly
            ? rows.Select(r => r.ParentId).ToHashSet()
            : [];
        return rows.Select(r => r.MenuId).Where(id => !parentIds.Contains(id)).ToList();
    }

    public async Task<IReadOnlyList<long>> GetMenuIdsByPermsAsync(string domain,
        IReadOnlyCollection<string> perms, CancellationToken ct = default)
    {
        var codes = perms as string[] ?? perms.ToArray();
        if (codes.Length == 0)
        {
            return [];
        }

        return await Select()
            .Where(a => a.Domain == domain && a.MenuType == SystemConstants.TypeButton)
            .Where(a => codes.Contains(a.Perms!))
            .ToListAsync(a => a.MenuId, ct);
    }

    public async Task<IReadOnlyList<string>> GetMenuPermsAsync(string domain,
        IReadOnlyCollection<long> menuIds, CancellationToken ct = default)
    {
        var idArray = menuIds as long[] ?? menuIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }

        return await Select()
            .Where(a => a.Domain == domain && idArray.Contains(a.MenuId))
            .Where(a => a.Perms != null && a.Perms != "")
            .ToListAsync(a => a.Perms!, ct);
    }

    private ISelect<SysMenu> Select()
        => fsql.Select<SysMenu>();
}
