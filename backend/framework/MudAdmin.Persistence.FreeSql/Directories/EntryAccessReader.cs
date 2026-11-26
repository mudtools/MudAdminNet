using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Auth;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 入口权限只读实现：以角色菜单与业务应用可见范围实时判定，禁止使用 loginUser 快照缓存
/// （发布/下架与授权变更必须立即生效）。
/// </summary>
public sealed class EntryAccessReader(IFreeSql fsql, ICurrentUser currentUser) : IEntryAccessReader
{
    public async Task<bool> CanEnterAsync(long userId, string domain, string deviceType,
        CancellationToken ct = default)
    {
        if (domain != SysMenuDomains.Admin && domain != SysMenuDomains.Biz)
        {
            return false;
        }

        var authorized = await BusinessAppVisibility.ResolveAuthorizedMenusAsync(fsql, currentUser, userId, ct);
        var menus = await fsql.Select<SysMenu>()
            .Where(a => a.Domain == domain && a.Status == SystemConstants.Normal)
            .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
            .ToListAsync(ct);
        if (menus.Count == 0)
        {
            return false;
        }

        if (authorized is not null)
        {
            menus = menus.Where(menu => authorized.Contains(menu.MenuId)).ToList();
            if (menus.Count == 0)
            {
                return false;
            }
        }

        if (domain == SysMenuDomains.Admin)
        {
            return true;
        }

        var apps = await fsql.Select<SysBusinessApp>()
            .Where(a => a.Status == SysBusinessAppStatuses.Published)
            .ToListAsync(ct);
        if (apps.Count == 0)
        {
            return menus.Any(menu => menu.BusinessAppId is null);
        }

        var appIds = apps.Select(a => a.Id).ToArray();
        var scopes = await fsql.Select<SysBusinessAppScope>()
            .Where(a => appIds.Contains(a.BusinessAppId))
            .ToListAsync(ct);
        var visibleApps = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(fsql, currentUser, userId, apps,
            scopes, ct);

        return menus.Any(menu => menu.BusinessAppId is not { } appId || visibleApps.Contains(appId));
    }
}
