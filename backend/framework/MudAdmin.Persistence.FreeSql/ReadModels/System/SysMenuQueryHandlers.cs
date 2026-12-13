using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Auth;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层；路由/树构建等纯逻辑复用 Application.SysMenuPresentation。

/// <summary>
/// 菜单列表 Handler（对应源 selectMenuList）：超管看全量，普通用户按"角色-菜单"过滤（角色须正常）；
/// 筛选 menuName 模糊、visible/status/menuType/parentId 等值；排序 parentId、orderNum 升序。
/// </summary>
public sealed class GetSysMenuListQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysMenuListQuery, IReadOnlyList<SysMenuVo>>
{
    public async ValueTask<IReadOnlyList<SysMenuVo>> Handle(GetSysMenuListQuery query, CancellationToken cancellationToken)
    {
        var menus = await MenuQueries.LoadAsync(fsql, currentUser, false,
            query.MenuName, query.Visible, query.Status, query.MenuType, query.ParentId, cancellationToken, query.Keyword,
            domain: query.Domain, businessAppId: query.BusinessAppId, mobile: query.Mobile);
        return menus.Select(MenuQueries.Map).ToList();
    }
}

/// <summary>菜单详情 Handler（对应源 selectMenuById → selectVoById）</summary>
public sealed class GetSysMenuQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysMenuQuery, SysMenuVo?>
{
    public async ValueTask<SysMenuVo?> Handle(GetSysMenuQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysMenu>().Where(a => a.MenuId == query.MenuId).FirstAsync(cancellationToken);
        return entity is null ? null : MenuQueries.Map(entity);
    }
}

/// <summary>菜单下拉树 Handler（对应源 treeselect）</summary>
public sealed class GetSysMenuTreeSelectQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysMenuTreeSelectQuery, IReadOnlyList<SysMenuTreeVo>>
{
    public async ValueTask<IReadOnlyList<SysMenuTreeVo>> Handle(GetSysMenuTreeSelectQuery query, CancellationToken cancellationToken)
    {
        var menus = await MenuQueries.LoadAsync(fsql, currentUser, false,
            query.MenuName, query.Visible, query.Status, query.MenuType, query.ParentId, cancellationToken,
            domain: query.Domain);
        return SysMenuPresentation.BuildTree(menus.Select(MenuQueries.Map).ToList());
    }
}

/// <summary>角色菜单树 Handler（对应源 roleMenuTreeselect：checkedKeys + 当前用户可见菜单树，按域裁剪）</summary>
public sealed class GetRoleMenuTreeSelectQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    ISysRoleRepository roleRepository,
    ISysMenuReader menuReader)
    : IQueryHandler<GetRoleMenuTreeSelectQuery, SysRoleMenuTreeVo>
{
    public async ValueTask<SysRoleMenuTreeVo> Handle(GetRoleMenuTreeSelectQuery query, CancellationToken cancellationToken)
    {
        // 授权树必须单域：缺省域会退化为"全端混排树"，正是按域授权要消除的口径。
        var domain = query.Domain?.Trim();
        if (domain is not (SysMenuDomains.Admin or SysMenuDomains.Biz))
        {
            throw new ServiceException("菜单所属域非法");
        }

        var role = await roleRepository.GetAsync(query.RoleId, cancellationToken);
        var checkedKeys = role is null
            ? []
            : await menuReader.GetRoleMenuIdsAsync(query.RoleId, role.MenuCheckStrictly == true, domain,
                cancellationToken);

        var menus = await MenuQueries.LoadAsync(fsql, currentUser, false, null, null, null, null, null,
            cancellationToken, domain: domain, authorizationView: query.AuthorizationView);
        return new SysRoleMenuTreeVo
        {
            CheckedKeys = checkedKeys,
            Menus = SysMenuPresentation.BuildTree(menus.Select(MenuQueries.Map).ToList())
        };
    }
}

/// <summary>
/// 当前用户动态路由 Handler（对应源 getRouters）：
/// 仅目录/菜单（M/C）且状态正常；超管取全量，普通用户按角色授权过滤；先按 parentId 建树再转 RouterVo。
/// </summary>
public sealed class GetRoutersQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    MudAdmin.Api.Contracts.Directory.IClientPolicyReader clientPolicyReader)
    : IQueryHandler<GetRoutersQuery, IReadOnlyList<RouterVo>>
{
    public async ValueTask<IReadOnlyList<RouterVo>> Handle(GetRoutersQuery query, CancellationToken cancellationToken)
    {
        // 域以已验签 token 的 clientid 为真相源；缺失、未登记或停用客户端一律拒绝，不得回退管理域。
        var clientId = currentUser.ClientId ?? string.Empty;
        var policy = ClientPolicyValidator.RequireEnabled(
            string.IsNullOrWhiteSpace(clientId)
                ? null
                : await clientPolicyReader.GetAsync(clientId, cancellationToken),
            clientId);
        var domain = policy.Domain;

        HashSet<long>? visibleApps = null;
        if (domain == SysMenuDomains.Biz && currentUser.UserId is { } userId)
        {
            var apps = await fsql.Select<SysBusinessApp>()
                .Where(a => a.Status == SysBusinessAppStatuses.Published)
                .ToListAsync(cancellationToken);
            if (apps.Count > 0)
            {
                var appIds = apps.Select(a => a.Id).ToArray();
                var scopes = await fsql.Select<SysBusinessAppScope>()
                    .Where(a => appIds.Contains(a.BusinessAppId))
                    .ToListAsync(cancellationToken);
                visibleApps = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(fsql, userId, apps,
                    scopes, cancellationToken);
            }
            else
            {
                visibleApps = [];
            }
        }

        var menus = await MenuQueries.LoadAsync(fsql, currentUser, true, null, null,
            SystemConstants.Normal, null, null, cancellationToken, includeAncestorDirs: true, domain: domain,
            visibleBusinessApps: visibleApps);
        if (string.Equals(policy.DeviceType, "app", StringComparison.OrdinalIgnoreCase))
        {
            // APP 以 Mobile 菜单为种子重建目录闭包，非 Mobile 菜单与无入口目录一律剪除。
            menus = MenuQueries.FilterAppRoutes(menus);
        }
        if (menus.Count == 0)
        {
            return [];
        }

        var tree = MenuQueries.BuildDomainTree(menus);
        return SysMenuPresentation.BuildRouters(tree);
    }
}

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
