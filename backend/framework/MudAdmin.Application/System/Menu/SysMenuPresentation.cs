using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>
/// 菜单展示层构建（纯函数，无 IO）
/// 放在应用层是因为它只依赖领域实体与契约 DTO，可单测；FreeSql 查询留在 Infrastructure.ReadModels。
/// </summary>
public static class SysMenuPresentation
{
    /// <summary>路由名称前缀（源 getRouteName：path 首字母大写；菜单内部跳转为空）</summary>
    public static string RouteNameOf(long parentId, string? menuType, string? isFrame, string? path)
    {
        var isMenuFrame = parentId == SystemConstants.TopParentId
                          && menuType == SystemConstants.TypeMenu
                          && isFrame == SystemConstants.No;
        return isMenuFrame ? string.Empty : StringUtils.UpperFirst(path);
    }

    /// <summary>
    /// 路由读侧祖先闭包：从已授权菜单沿父链补齐容器目录 ID。
    /// 只补 <paramref name="containerIds"/> 内的目录；父链断链或遇到非目录即停止，避免把未知层级带上路由。
    /// </summary>
    public static IReadOnlyList<long> ExpandWithAncestors(IReadOnlyCollection<long> menuIds,
        IReadOnlyDictionary<long, long> parentById, IReadOnlySet<long> containerIds, int maxDepth = 32)
    {
        if (menuIds.Count == 0)
        {
            return [];
        }

        var result = new List<long>(menuIds.Count);
        var seen = new HashSet<long>();
        foreach (var menuId in menuIds)
        {
            if (seen.Add(menuId))
            {
                result.Add(menuId);
            }
        }

        foreach (var menuId in menuIds)
        {
            var current = menuId;
            for (var depth = 0; depth < maxDepth; depth++)
            {
                if (!parentById.TryGetValue(current, out var parentId)
                    || parentId == SystemConstants.TopParentId
                    || !containerIds.Contains(parentId))
                {
                    break;
                }
                if (seen.Add(parentId))
                {
                    result.Add(parentId);
                }
                current = parentId;
            }
        }

        return result;
    }

    /// <summary>构建前端路由（源 buildMenus：目录递归、一级菜单内部跳转、一级内链三种形态）</summary>
    public static IReadOnlyList<RouterVo> BuildRouters(IReadOnlyList<SysMenu> menus)
    {
        if (menus.Count == 0)
        {
            return [];
        }

        var routers = new List<RouterVo>(menus.Count);
        foreach (var menu in menus)
        {
            var router = new RouterVo
            {
                Hidden = menu.Visible == SystemConstants.Disable,
                Name = RouteNameOf(menu.ParentId, menu.MenuType, menu.IsFrame, menu.Path) + menu.MenuId,
                Path = menu.RouterPath,
                Component = menu.ComponentInfo,
                Query = menu.QueryParam,
                Ext = menu.Ext,
                Domain = menu.Domain,
                BusinessAppId = menu.BusinessAppId,
                Mobile = menu.Mobile,
                Group = menu.Group,
                Meta = BuildMeta(menu.MenuName, menu.I18nKey, menu.Icon, menu.IsCache == SystemConstants.No,
                    menu.Path, menu.ActiveMenu, menu.Group)
            };

            if (menu.Children.Count > 0 && menu.MenuType == SystemConstants.TypeDir)
            {
                router.AlwaysShow = true;
                router.Redirect = SystemConstants.NoRedirect;
                router.Children = BuildRouters(menu.Children).ToList();
            }
            else if (menu.IsMenuFrame)
            {
                // 一级菜单内部跳转：外层仅承载 Layout，真实页面放到 children
                router.Meta = null;
                router.Children =
                [
                    new RouterVo
                    {
                        Path = menu.Path,
                        Component = menu.Component,
                        Name = StringUtils.UpperFirst(menu.Path) + menu.MenuId,
                        Query = menu.QueryParam,
                        Ext = menu.Ext,
                        Domain = menu.Domain,
                        BusinessAppId = menu.BusinessAppId,
                        Mobile = menu.Mobile,
                        Meta = BuildMeta(menu.MenuName, menu.I18nKey, menu.Icon, menu.IsCache == SystemConstants.No,
                            menu.Path, menu.ActiveMenu, menu.Group)
                    }
                ];
            }
            else if (menu.ParentId == SystemConstants.TopParentId && menu.IsInnerLink)
            {
                // 一级内链：外层 path 固定 "/"，子路由指向替换后的内链地址
                router.Group = menu.Group;
                router.Meta = new RouterMetaVo { Title = menu.MenuName, I18nKey = menu.I18nKey, Icon = menu.Icon, Group = menu.Group };
                router.Path = "/";
                var routerPath = SysMenu.InnerLinkReplaceEach(menu.Path) ?? string.Empty;
                router.Children =
                [
                    new RouterVo
                    {
                        Path = routerPath,
                        Component = SystemConstants.InnerLink,
                        Name = StringUtils.UpperFirst(routerPath) + menu.MenuId,
                        Ext = menu.Ext,
                        Domain = menu.Domain,
                        BusinessAppId = menu.BusinessAppId,
                        Mobile = menu.Mobile,
                        Meta = new RouterMetaVo { Title = menu.MenuName, I18nKey = menu.I18nKey, Icon = menu.Icon, Link = menu.Path, Group = menu.Group }
                    }
                ];
            }

            routers.Add(router);
        }
        return routers;
    }

    /// <summary>
    /// 构建菜单下拉树（源 buildMenuTreeSelect → TreeBuildUtils.build(list, parser)）：
    /// 根节点取列表首元素的 parentId（源端语义），再按 parentId 递归装配。
    /// </summary>
    public static IReadOnlyList<SysMenuTreeVo> BuildTree(IReadOnlyList<SysMenuVo> menus)
    {
        if (menus.Count == 0)
        {
            return [];
        }

        var byParent = new Dictionary<long, List<SysMenuVo>>();
        foreach (var menu in menus)
        {
            if (!byParent.TryGetValue(menu.ParentId, out var list))
            {
                list = [];
                byParent[menu.ParentId] = list;
            }
            list.Add(menu);
        }

        var result = new List<SysMenuTreeVo>();
        AppendChildren(byParent, menus[0].ParentId, result, 0);
        return result;
    }

    private static void AppendChildren(Dictionary<long, List<SysMenuVo>> byParent, long parentId,
        List<SysMenuTreeVo> target, int depth)
    {
        if (depth >= 32 || !byParent.TryGetValue(parentId, out var children))
        {
            return;
        }

        foreach (var menu in children)
        {
            var node = new SysMenuTreeVo
            {
                Id = menu.MenuId,
                ParentId = menu.ParentId,
                Label = menu.MenuName,
                Weight = menu.OrderNum,
                MenuType = menu.MenuType,
                Icon = menu.Icon,
                Perms = menu.Perms,
                Visible = menu.Visible,
                Status = menu.Status
            };
            AppendChildren(byParent, menu.MenuId, node.Children, depth + 1);
            target.Add(node);
        }
    }

    /// <summary>源 MetaVo 5 参构造语义：link 仅 http(s) 时输出，activeMenu 仅 "/" 开头时输出</summary>
    private static RouterMetaVo BuildMeta(string? title, string? i18nKey, string? icon, bool noCache, string? link,
        string? activeMenu, string? group = null)
        => new()
        {
            Title = title,
            I18nKey = i18nKey,
            Icon = icon,
            Group = group,
            NoCache = noCache,
            Link = SysMenu.IsHttp(link) ? link : null,
            ActiveMenu = !string.IsNullOrEmpty(activeMenu) && activeMenu.StartsWith('/') ? activeMenu : null
        };

}
