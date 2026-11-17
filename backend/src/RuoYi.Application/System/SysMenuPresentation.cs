using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Application.System;

/// <summary>
/// 菜单展示层构建（纯函数，无 IO）：对应源 buildMenus / buildMenuTreeSelect。
/// 放在应用层是因为它只依赖领域实体与契约 DTO，可单测；FreeSql 查询留在 Infrastructure.ReadModels。
/// </summary>
public static class SysMenuPresentation
{
    /// <summary>路由名称前缀（源 getRouteName：path 首字母大写；菜单内部跳转为空）</summary>
    public static string RouteNameOf(long parentId, string? menuType, string? isFrame, string? path)
    {
        var isMenuFrame = parentId == SystemConstants.TOP_PARENT_ID
                          && menuType == SystemConstants.TYPE_MENU
                          && isFrame == SystemConstants.NO;
        return isMenuFrame ? string.Empty : Capitalize(path);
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
                Hidden = menu.Visible == SystemConstants.DISABLE,
                Name = RouteNameOf(menu.ParentId, menu.MenuType, menu.IsFrame, menu.Path) + menu.MenuId,
                Path = menu.RouterPath,
                Component = menu.ComponentInfo,
                Query = menu.QueryParam,
                Ext = menu.Ext,
                Meta = BuildMeta(menu.MenuName, menu.Icon, menu.IsCache == SystemConstants.NO,
                    menu.Path, menu.ActiveMenu)
            };

            if (menu.Children.Count > 0 && menu.MenuType == SystemConstants.TYPE_DIR)
            {
                router.AlwaysShow = true;
                router.Redirect = SystemConstants.NO_REDIRECT;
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
                        Name = Capitalize(menu.Path) + menu.MenuId,
                        Query = menu.QueryParam,
                        Ext = menu.Ext,
                        Meta = BuildMeta(menu.MenuName, menu.Icon, menu.IsCache == SystemConstants.NO,
                            menu.Path, menu.ActiveMenu)
                    }
                ];
            }
            else if (menu.ParentId == SystemConstants.TOP_PARENT_ID && menu.IsInnerLink)
            {
                // 一级内链：外层 path 固定 "/"，子路由指向替换后的内链地址
                router.Meta = new RouterMetaVo { Title = menu.MenuName, Icon = menu.Icon };
                router.Path = "/";
                var routerPath = SysMenu.InnerLinkReplaceEach(menu.Path) ?? string.Empty;
                router.Children =
                [
                    new RouterVo
                    {
                        Path = routerPath,
                        Component = SystemConstants.INNER_LINK,
                        Name = Capitalize(routerPath) + menu.MenuId,
                        Ext = menu.Ext,
                        Meta = new RouterMetaVo { Title = menu.MenuName, Icon = menu.Icon, Link = menu.Path }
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
                Visible = menu.Visible,
                Status = menu.Status
            };
            AppendChildren(byParent, menu.MenuId, node.Children, depth + 1);
            target.Add(node);
        }
    }

    /// <summary>源 MetaVo 5 参构造语义：link 仅 http(s) 时输出，activeMenu 仅 "/" 开头时输出</summary>
    private static RouterMetaVo BuildMeta(string? title, string? icon, bool noCache, string? link, string? activeMenu)
        => new()
        {
            Title = title,
            Icon = icon,
            NoCache = noCache,
            Link = SysMenu.IsHttp(link) ? link : null,
            ActiveMenu = !string.IsNullOrEmpty(activeMenu) && activeMenu.StartsWith('/') ? activeMenu : null
        };

    private static string Capitalize(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : char.ToUpperInvariant(text[0]) + text[1..];
}
