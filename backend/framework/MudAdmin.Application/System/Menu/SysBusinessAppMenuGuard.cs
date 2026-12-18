using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// 业务应用菜单归属与发布态完整性守卫。
/// 归属口径：入口自身归属本应用；祖先链不得出现其他应用的目录；未归属公共目录允许复用。
/// </summary>
internal static class SysBusinessAppMenuGuard
{
    /// <summary>新挂载校验：菜单必须正常、业务域，且祖先链无其他应用目录。</summary>
    public static Task EnsureAssignableAsync(ISysMenuRepository repository, SysMenu menu,
        long businessAppId, CancellationToken ct)
        => EnsureChainAsync(repository, menu, businessAppId, requireNormal: true, ct);

    /// <summary>
    /// 已归属菜单的结构变更校验：只校验业务域与祖先链归属，不因自身停用而拒绝。
    /// 停用/删除等破坏性变更由发布态完整性守卫负责拦截。
    /// </summary>
    public static Task EnsureChainAssignableAsync(ISysMenuRepository repository, SysMenu menu,
        long businessAppId, CancellationToken ct)
        => EnsureChainAsync(repository, menu, businessAppId, requireNormal: false, ct);

    private static async Task EnsureChainAsync(ISysMenuRepository repository, SysMenu menu,
        long businessAppId, bool requireNormal, CancellationToken ct)
    {
        if (menu.MenuType is not (SystemConstants.TypeDir or SystemConstants.TypeMenu))
        {
            throw new ServiceException($"菜单'{menu.MenuName}'不是目录或菜单，不能挂载到业务应用");
        }
        if (menu.Domain != SysMenuDomains.Biz)
        {
            throw new ServiceException($"菜单'{menu.MenuName}'不属于业务域，不能挂载到业务应用");
        }
        if (requireNormal && menu.Status != SystemConstants.Normal)
        {
            throw new ServiceException($"菜单'{menu.MenuName}'已停用，不能挂载到业务应用");
        }
        if (menu.BusinessAppId.HasValue && menu.BusinessAppId != businessAppId)
        {
            throw new ServiceException($"菜单'{menu.MenuName}'已归属其他业务应用");
        }

        var seen = new HashSet<long> { menu.MenuId };
        var parentId = menu.ParentId;
        while (parentId != SystemConstants.TopParentId)
        {
            if (!seen.Add(parentId))
            {
                throw new ServiceException($"菜单'{menu.MenuName}'的上级链路存在循环，不能挂载到业务应用");
            }
            var parent = await repository.GetAsync(parentId, ct)
                         ?? throw new ServiceException($"菜单'{menu.MenuName}'的上级目录不存在，不能挂载到业务应用");
            if (parent.MenuType != SystemConstants.TypeDir)
            {
                throw new ServiceException($"菜单'{menu.MenuName}'的上级'{parent.MenuName}'不是目录，不能挂载到业务应用");
            }
            if (parent.Domain != SysMenuDomains.Biz)
            {
                throw new ServiceException($"菜单'{menu.MenuName}'的上级目录'{parent.MenuName}'不属于业务域");
            }
            if (parent.Status != SystemConstants.Normal)
            {
                throw new ServiceException($"菜单'{menu.MenuName}'的上级目录'{parent.MenuName}'已停用，不能挂载到业务应用");
            }
            if (parent.BusinessAppId is { } ownerAppId && ownerAppId != businessAppId)
            {
                throw new ServiceException(
                    $"菜单'{menu.MenuName}'的上级目录'{parent.MenuName}'已归属其他业务应用，不能挂载");
            }
            parentId = parent.ParentId;
        }
    }

    /// <summary>收集子树内所有归属业务应用（含自身），用于菜单结构变更后的发布态校验。</summary>
    public static async Task<HashSet<long>> CollectSubtreeAppIdsAsync(ISysMenuRepository repository,
        long menuId, CancellationToken ct)
    {
        var result = new HashSet<long>();
        var seen = new HashSet<long> { menuId };
        var queue = new Queue<long>();
        queue.Enqueue(menuId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var menu = await repository.GetAsync(current, ct);
            if (menu?.BusinessAppId is { } appId)
            {
                result.Add(appId);
            }
            foreach (var child in await repository.GetByParentIdAsync(current, ct))
            {
                if (seen.Add(child.MenuId))
                {
                    queue.Enqueue(child.MenuId);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// 已发布应用必须始终保留至少一个完整入口；菜单写操作提交前对受影响应用逐个校验，失败即回滚。
    /// 事务内读取写后状态，禁止“先写后校验但不回滚”。
    /// </summary>
    public static async Task EnsurePublishedIntegrityAsync(ISysBusinessAppRepository repository,
        ISysMenuReader menuReader, IEnumerable<long> businessAppIds, CancellationToken ct)
    {
        foreach (var businessAppId in businessAppIds.Where(id => id > 0).Distinct())
        {
            var app = await repository.GetAsync(businessAppId, ct);
            if (app is null || !app.IsPublished)
            {
                continue;
            }
            if (!await menuReader.HasValidBusinessAppEntryAsync(businessAppId, ct))
            {
                throw new ServiceWarnException(
                    $"业务应用'{app.Name}'已发布，当前操作将使其失去有效入口，请先下架后再调整菜单");
            }
        }
    }
}
