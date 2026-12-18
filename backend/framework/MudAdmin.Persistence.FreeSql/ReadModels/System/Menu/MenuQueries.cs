using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Auth;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>菜单读侧共享查询：用户维度过滤 + 条件筛选 + 投影</summary>
internal static class MenuQueries
{
    public static async Task<List<SysMenu>> LoadAsync(IFreeSql fsql, ICurrentUser currentUser, bool onlyDirAndMenu,
        string? menuName, string? visible, string? status, string? menuType, long? parentId, CancellationToken cancellationToken,
        string? keyword = null, bool includeAncestorDirs = false, string? domain = null, long? businessAppId = null,
        bool? mobile = null, HashSet<long>? visibleBusinessApps = null, bool authorizationView = false)
    {
        var select = fsql.Select<SysMenu>();

        // 授权视图：角色授权弹窗需要"本域可授权全集"，否则委派管理员无法给人授权自己没见过的菜单；
        // 只放开菜单配置元数据，写操作仍由 role:edit + 数据范围守卫。
        if (!currentUser.IsAdmin && !authorizationView)
        {
            if (currentUser.UserId is not { } userId)
            {
                return [];
            }

            var roleIds = await fsql.Select<SysUserRole>().Where(a => a.UserId == userId)
                .ToListAsync(a => a.RoleId, cancellationToken);
            if (roleIds.Count == 0)
            {
                return [];
            }

            var normalRoleIds = await fsql.Select<SysRole>()
                .Where(a => roleIds.Contains(a.RoleId) && a.Status == SystemConstants.Normal)
                .ToListAsync(a => a.RoleId, cancellationToken);
            if (normalRoleIds.Count == 0)
            {
                return [];
            }

            var menuIds = await fsql.Select<SysRoleMenu>()
                .Where(a => normalRoleIds.Contains(a.RoleId))
                .Distinct()
                .ToListAsync(a => a.MenuId, cancellationToken);
            if (menuIds.Count == 0)
            {
                return [];
            }

            if (includeAncestorDirs)
            {
                // 路由读侧闭包：只补正常状态的容器目录，不写 sys_role_menu，不扩大功能授权
                var navigable = await fsql.Select<SysMenu>()
                    .WhereIf(!string.IsNullOrEmpty(domain), a => a.Domain == domain)
                    .Where(a => a.Status == SystemConstants.Normal
                                && (a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu))
                    .ToListAsync(cancellationToken);
                var parentById = navigable.ToDictionary(menu => menu.MenuId, menu => menu.ParentId);
                var containerIds = navigable
                    .Where(menu => menu.MenuType == SystemConstants.TypeDir)
                    .Select(menu => menu.MenuId)
                    .ToHashSet();
                menuIds = SysMenuPresentation.ExpandWithAncestors(menuIds, parentById, containerIds).ToList();
            }

            select = select.Where(a => menuIds.Contains(a.MenuId));
        }

        if (onlyDirAndMenu)
        {
            select = select.Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu);
        }

        var rows = await select
            .WhereIf(!string.IsNullOrEmpty(menuName), a => a.MenuName.Contains(menuName!))
            .WhereIf(!string.IsNullOrEmpty(visible), a => a.Visible == visible)
            .WhereIf(!string.IsNullOrEmpty(status), a => a.Status == status)
            .WhereIf(!string.IsNullOrEmpty(menuType), a => a.MenuType == menuType)
            .WhereIf(parentId.HasValue, a => a.ParentId == parentId)
            .WhereIf(!string.IsNullOrEmpty(domain), a => a.Domain == domain)
            .WhereIf(businessAppId.HasValue, a => a.BusinessAppId == businessAppId)
            .WhereIf(mobile.HasValue, a => a.Mobile == mobile!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a =>
                a.MenuName.Contains(keyword!) ||
                a.Path!.Contains(keyword!) ||
                a.Perms!.Contains(keyword!) ||
                a.Component!.Contains(keyword!))
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(cancellationToken);

        if (visibleBusinessApps is not null)
        {
            // 通用菜单（未挂应用）保持可用；应用菜单只保留已发布且当前用户可见的应用。
            rows = rows
                .Where(menu => menu.BusinessAppId is not { } appId || visibleBusinessApps.Contains(appId))
                .ToList();
        }

        return rows;
    }

    /// <summary>APP 路由仅保留 Mobile 菜单及其正常目录祖先，避免空目录树和非移动端入口。</summary>
    public static List<SysMenu> FilterAppRoutes(List<SysMenu> menus)
    {
        var normalMenus = menus.Where(menu => menu.Status == SystemConstants.Normal
                                               && string.Equals(menu.Domain, SysMenuDomains.Biz, StringComparison.Ordinal)).ToList();
        var seedIds = normalMenus
            .Where(menu => menu.MenuType == SystemConstants.TypeMenu && menu.Mobile)
            .Select(menu => menu.MenuId)
            .ToList();
        if (seedIds.Count == 0)
        {
            return [];
        }

        var parentById = normalMenus.ToDictionary(menu => menu.MenuId, menu => menu.ParentId);
        var directoryIds = normalMenus
            .Where(menu => menu.MenuType == SystemConstants.TypeDir)
            .Select(menu => menu.MenuId)
            .ToHashSet();
        var visibleIds = SysMenuPresentation.ExpandWithAncestors(seedIds, parentById, directoryIds).ToHashSet();
        return normalMenus.Where(menu => visibleIds.Contains(menu.MenuId)).ToList();
    }

    /// <summary>按 parentId 装配领域树（源 TreeBuildUtils.build(menus, TOP_PARENT_ID, ...)）</summary>
    public static List<SysMenu> BuildDomainTree(List<SysMenu> menus)
    {
        var byParent = menus.GroupBy(m => m.ParentId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var menu in menus)
        {
            menu.SetChildren(byParent.TryGetValue(menu.MenuId, out var children) ? children : []);
        }
        return byParent.TryGetValue(SystemConstants.TopParentId, out var roots) ? roots : [];
    }

    public static SysMenuVo Map(SysMenu a) => new()
    {
        MenuId = a.MenuId,
        MenuName = a.MenuName,
        I18nKey = a.I18nKey,
        ParentId = a.ParentId,
        OrderNum = a.OrderNum,
        Path = a.Path,
        Component = a.Component,
        QueryParam = a.QueryParam,
        IsFrame = a.IsFrame,
        IsCache = a.IsCache,
        MenuType = a.MenuType,
        Visible = a.Visible,
        Status = a.Status,
        Perms = a.Perms,
        Icon = a.Icon,
        ActiveMenu = a.ActiveMenu,
        Ext = a.Ext,
        Domain = a.Domain,
        BusinessAppId = a.BusinessAppId,
        Mobile = a.Mobile,
        CreateDept = a.CreateDept,
        Remark = a.Remark,
        CreateTime = a.CreateTime
    };
}
