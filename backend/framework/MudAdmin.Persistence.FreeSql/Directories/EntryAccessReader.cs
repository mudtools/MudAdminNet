using FreeSql;

using MudAdmin.Application.Auth;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.Application.Auth.Ports;
namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 入口权限只读实现：以角色菜单与业务应用可见范围实时判定，禁止使用 loginUser 快照缓存
/// （发布/下架与授权变更必须立即生效）。
/// </summary>
public sealed class EntryAccessReader(IFreeSql fsql) : IEntryAccessReader
{
    public async Task<bool> CanEnterAsync(long userId, bool isAdmin, string domain, string deviceType,
        CancellationToken ct = default)
    {
        if (domain != SysMenuDomains.Admin && domain != SysMenuDomains.Biz)
        {
            return false;
        }

        var authorized = await BusinessAppVisibility.ResolveAuthorizedMenusAsync(fsql, isAdmin, userId, ct);
        var menus = await fsql.Select<SysMenu>()
            .Where(a => a.Domain == domain && a.Status == SystemConstants.Normal)
            .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
            .ToListAsync(ct);
        if (menus.Count == 0)
        {
            return false;
        }

        var accessible = authorized is null
            ? menus
            : menus.Where(menu => authorized.Contains(menu.MenuId)).ToList();
        if (accessible.Count == 0)
        {
            return false;
        }

        if (domain == SysMenuDomains.Admin)
        {
            return true;
        }

        var apps = await fsql.Select<SysBusinessApp>()
            .Where(a => a.Status == SysBusinessAppStatuses.Published)
            .ToListAsync(ct);
        var appIds = apps.Select(a => a.Id).ToArray();
        var scopes = await fsql.Select<SysBusinessAppScope>()
            .Where(a => appIds.Contains(a.BusinessAppId))
            .ToListAsync(ct);
        var visibleApps = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(fsql, userId, apps, scopes, ct);
        bool IsVisible(SysMenu menu) => menu.BusinessAppId is not { } appId || visibleApps.Contains(appId);

        if (string.Equals(deviceType, "app", StringComparison.OrdinalIgnoreCase))
        {
            // 与 getRouters 使用同一 C 型种子规则，并要求整条祖先链可见，避免入口通过但路由为空。
            var byId = menus.ToDictionary(menu => menu.MenuId);
            return SysBusinessAppEntryResolver.Resolve(menus)
                .Any(entry => entry.Mobile
                              && accessible.Any(menu => menu.MenuId == entry.MenuId)
                              && IsChainVisible(byId, entry.MenuId, IsVisible));
        }

        static bool IsChainVisible(Dictionary<long, SysMenu> byId, long menuId, Func<SysMenu, bool> isVisible)
        {
            var seen = new HashSet<long>();
            var current = menuId;
            while (true)
            {
                if (!seen.Add(current)
                    || !byId.TryGetValue(current, out var menu)
                    || !isVisible(menu))
                {
                    return false;
                }
                if (menu.ParentId == SystemConstants.TopParentId)
                {
                    return true;
                }
                current = menu.ParentId;
            }
        }

        // biz/pc 保持既有业务域规则；应用菜单仍须已发布且命中可见范围。
        return accessible.Any(IsVisible);
    }
}
