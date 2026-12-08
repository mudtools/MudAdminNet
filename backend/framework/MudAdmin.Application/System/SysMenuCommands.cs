using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增菜单（对应源 POST /system/menu；名称唯一 + 外链地址 + 路由唯一）</summary>
public sealed record AddSysMenuCommand(SysMenuBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改菜单（对应源 PUT /system/menu；名称唯一 + 外链地址 + 上级不能自己 + 路由唯一）</summary>
public sealed record UpdateSysMenuCommand(SysMenuBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除菜单（对应源 DELETE /system/menu/{menuId}；子菜单/已分配 → 警告码 601）</summary>
public sealed record DeleteSysMenuCommand(long MenuId) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量级联删除菜单（对应源 DELETE /system/menu/cascade/{menuIds}；连带清理角色授权）</summary>
public sealed record DeleteSysMenuCascadeCommand(long[] MenuIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>路由唯一性判定（源 checkRouteConfigUnique：同级路径、根目录路径、同类菜单路由名称）</summary>
internal static class SysMenuRouteRules
{
    public static Task<bool> HasConflictAsync(ISysMenuReader reader, SysMenuBo body, CancellationToken ct)
        => HasConflictAsync(reader, body.MenuId ?? -1L, body.ParentId ?? SystemConstants.TopParentId,
            body.MenuType, body.IsFrame, body.Path, ct);

    public static async Task<bool> HasConflictAsync(ISysMenuReader reader, long menuId, long parentId,
        string? menuType, string? isFrame, string? path, CancellationToken ct)
    {
        if (menuType == SystemConstants.TypeButton)
        {
            return false;
        }

        var routeName = SysMenuPresentation.RouteNameOf(parentId, menuType, isFrame, path);
        if (string.IsNullOrEmpty(routeName))
        {
            routeName = path;
        }

        foreach (var candidate in await reader.GetRouteCandidatesAsync(ct))
        {
            if (candidate.MenuId == menuId)
            {
                continue;
            }

            var dbPath = candidate.Path;
            var dbRouteName = SysMenuPresentation.RouteNameOf(candidate.ParentId, candidate.MenuType,
                candidate.IsFrame, candidate.Path);
            if (string.IsNullOrEmpty(dbRouteName))
            {
                dbRouteName = dbPath;
            }

            // 同级下相同路由路径
            if (Same(path, dbPath) && parentId == candidate.ParentId)
            {
                return true;
            }
            // 根目录下路由必须唯一
            if (Same(path, dbPath)
                && parentId == SystemConstants.TopParentId
                && candidate.ParentId == SystemConstants.TopParentId)
            {
                return true;
            }
            // 路由名称需全局唯一（同类菜单）
            if (Same(routeName, dbRouteName) && candidate.MenuType == menuType)
            {
                return true;
            }
        }
        return false;
    }

    private static bool Same(string? left, string? right)
        => !string.IsNullOrEmpty(left) && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

/// <summary>新增菜单 Handler（校验顺序与源控制器一致：名称 → 外链地址 → 路由唯一）</summary>
public sealed class AddSysMenuCommandHandler(
    ISysMenuRepository repository,
    ISysMenuReader reader,
    ISysBusinessAppRepository businessAppRepository)
    : ICommandHandler<AddSysMenuCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysMenuCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var parentId = body.ParentId ?? SystemConstants.TopParentId;

        if (body.MenuName is not null && await repository.ExistsByNameAsync(body.MenuName, parentId, null, cancellationToken))
        {
            throw new ServiceException($"新增菜单'{body.MenuName}'失败，菜单名称已存在");
        }
        if (body.IsFrame == SystemConstants.Yes && !SysMenu.IsHttp(body.Path))
        {
            throw new ServiceException($"新增菜单'{body.MenuName}'失败，地址必须以http(s)://开头");
        }
        if (await SysMenuRouteRules.HasConflictAsync(reader, body, cancellationToken))
        {
            throw new ServiceException($"新增菜单'{body.MenuName}'失败，路由名称或地址已存在");
        }

        var parent = await LoadParentAsync(repository, parentId, cancellationToken);
        await EnsureBusinessAppExistsAsync(businessAppRepository, body, cancellationToken);
        var domain = ResolveDomain(body, parent);
        if (body.MenuType == SystemConstants.TypeButton && parent is null)
        {
            throw new ServiceException("按钮必须挂在目录或菜单下");
        }

        var entity = SysMenu.Create(body.MenuName, parentId, body.OrderNum ?? 0, body.MenuType, body.Path,
            body.Component, body.QueryParam, body.IsFrame, body.IsCache, body.Visible, body.Status,
            body.Perms, body.Icon, body.ActiveMenu, body.Ext, body.Remark,
            domain, body.BusinessAppId, body.Mobile, body.I18nKey);
        if (body.MenuType == SystemConstants.TypeButton)
        {
            entity.InheritDomainBoundary(parent!);
        }
        if (entity.BusinessAppId is { } businessAppId && entity.MenuType is SystemConstants.TypeDir or SystemConstants.TypeMenu)
        {
            await SysBusinessAppMenuGuard.EnsureAssignableAsync(repository, entity, businessAppId,
                cancellationToken);
        }
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }

    internal static async Task<SysMenu?> LoadParentAsync(ISysMenuRepository repository, long parentId,
        CancellationToken ct)
    {
        if (parentId == SystemConstants.TopParentId)
        {
            return null;
        }
        return await repository.GetAsync(parentId, ct) ?? throw new ServiceException("上级菜单不存在");
    }

    internal static async Task EnsureBusinessAppExistsAsync(ISysBusinessAppRepository repository,
        SysMenuBo body, CancellationToken ct)
    {
        if (body.BusinessAppId is not { } appId)
        {
            return;
        }
        if (body.Domain is not null && body.Domain != SysMenuDomains.Biz)
        {
            throw new ServiceException("只有业务域菜单可以归属业务应用");
        }
        if (await repository.GetAsync(appId, ct) is null)
        {
            throw new ServiceException("业务应用不存在");
        }
    }

    /// <summary>子菜单必须与上级同域；顶级菜单缺省为管理域。</summary>
    internal static string ResolveDomain(SysMenuBo body, SysMenu? parent, string? currentDomain = null)
    {
        var domain = body.Domain ?? currentDomain ?? parent?.Domain ?? SysMenuDomains.Admin;
        if (parent is not null && domain != parent.Domain)
        {
            throw new ServiceException("子菜单必须与上级菜单同域");
        }
        return domain;
    }
}

/// <summary>修改菜单 Handler（校验顺序与源控制器一致）</summary>
public sealed class UpdateSysMenuCommandHandler(
    ISysMenuRepository repository,
    ISysMenuReader reader,
    ISysBusinessAppRepository businessAppRepository)
    : ICommandHandler<UpdateSysMenuCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysMenuCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.MenuId is not { } menuId)
        {
            throw new ServiceException("菜单主键不能为空");
        }

        var entity = await repository.GetAsync(menuId, cancellationToken) ?? throw new ServiceException("菜单不存在，无法修改");
        var parentId = body.ParentId ?? entity.ParentId;
        var menuType = body.MenuType ?? entity.MenuType;
        var path = body.Path ?? entity.Path;
        var isFrame = body.IsFrame ?? entity.IsFrame;
        if (body.MenuName is not null && await repository.ExistsByNameAsync(body.MenuName, parentId, menuId, cancellationToken))
        {
            throw new ServiceException($"修改菜单'{body.MenuName}'失败，菜单名称已存在");
        }
        if (isFrame == SystemConstants.Yes && !SysMenu.IsHttp(path))
        {
            throw new ServiceException($"修改菜单'{body.MenuName}'失败，地址必须以http(s)://开头");
        }
        if (parentId == menuId)
        {
            throw new ServiceException($"修改菜单'{body.MenuName}'失败，上级菜单不能选择自己");
        }
        if (await SysMenuRouteRules.HasConflictAsync(reader, menuId, parentId, menuType, isFrame, path,
                cancellationToken))
        {
            throw new ServiceException($"修改菜单'{body.MenuName}'失败，路由名称或地址已存在");
        }

        var parent = await AddSysMenuCommandHandler.LoadParentAsync(repository, parentId, cancellationToken);
        await AddSysMenuCommandHandler.EnsureBusinessAppExistsAsync(businessAppRepository, body, cancellationToken);
        var domain = menuType == SystemConstants.TypeButton
            ? AddSysMenuCommandHandler.ResolveDomain(body, parent)
            : AddSysMenuCommandHandler.ResolveDomain(body, parent, entity.Domain);
        var previousDomain = entity.Domain;
        var previousBusinessAppId = entity.BusinessAppId;
        var previousMobile = entity.Mobile;
        var affectedAppIds = new HashSet<long>();
        if (entity.MenuType == SystemConstants.TypeDir)
        {
            affectedAppIds = await SysBusinessAppMenuGuard.CollectSubtreeAppIdsAsync(repository, entity.MenuId,
                cancellationToken);
        }

        entity.UpdateDetails(body.MenuName, body.ParentId, body.OrderNum, body.MenuType, body.Path,
            body.Component, body.QueryParam, body.IsFrame, body.IsCache, body.Visible, body.Status,
            body.Perms, body.Icon, body.ActiveMenu, body.Ext, body.Remark,
            domain, body.BusinessAppId, body.Mobile, body.HasBusinessAppId, body.I18nKey);
        if (entity.MenuType == SystemConstants.TypeButton)
        {
            if (parent is null)
            {
                throw new ServiceException("按钮必须挂在目录或菜单下");
            }
            entity.InheritDomainBoundary(parent);
        }
        if (entity.BusinessAppId is { } currentAppId
            && entity.MenuType is SystemConstants.TypeDir or SystemConstants.TypeMenu)
        {
            if (currentAppId != previousBusinessAppId)
            {
                await SysBusinessAppMenuGuard.EnsureAssignableAsync(repository, entity, currentAppId,
                    cancellationToken);
            }
            else
            {
                await SysBusinessAppMenuGuard.EnsureChainAssignableAsync(repository, entity, currentAppId,
                    cancellationToken);
            }
        }

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }
        if (entity.MenuType is SystemConstants.TypeDir or SystemConstants.TypeMenu
            && (entity.Domain != previousDomain || entity.BusinessAppId != previousBusinessAppId
                || entity.Mobile != previousMobile))
        {
            await UpdateChildButtonBoundariesAsync(repository, entity, cancellationToken);
        }

        affectedAppIds.Add(previousBusinessAppId ?? 0);
        affectedAppIds.Add(entity.BusinessAppId ?? 0);
        await SysBusinessAppMenuGuard.EnsurePublishedIntegrityAsync(businessAppRepository, reader,
            affectedAppIds, cancellationToken);
        return null;
    }

    private static async Task UpdateChildButtonBoundariesAsync(ISysMenuRepository repository,
        SysMenu parent, CancellationToken ct)
    {
        var children = await repository.GetByParentIdAsync(parent.MenuId, ct);
        foreach (var child in children.Where(child => child.MenuType == SystemConstants.TypeButton))
        {
            child.InheritDomainBoundary(parent);
            if (!await repository.UpdateAsync(child, ct))
            {
                throw new ServiceException("操作失败");
            }
        }
    }
}

/// <summary>删除菜单 Handler（源 remove：子菜单/已分配 → R.warn；已发布应用入口受完整性守卫保护）</summary>
public sealed class DeleteSysMenuCommandHandler(
    ISysMenuRepository repository,
    ISysMenuReader reader,
    ISysBusinessAppRepository businessAppRepository)
    : ICommandHandler<DeleteSysMenuCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysMenuCommand command, CancellationToken cancellationToken)
    {
        if (await reader.CountChildrenAsync(command.MenuId, cancellationToken) > 0)
        {
            throw new ServiceWarnException("存在子菜单,不允许删除");
        }
        if (await reader.ExistsRoleAssignmentAsync(command.MenuId, cancellationToken))
        {
            throw new ServiceWarnException("菜单已分配,不允许删除");
        }

        var entity = await repository.GetAsync(command.MenuId, cancellationToken);
        await repository.DeleteAsync([command.MenuId], cancellationToken);
        if (entity?.BusinessAppId is { } businessAppId)
        {
            await SysBusinessAppMenuGuard.EnsurePublishedIntegrityAsync(businessAppRepository, reader,
                [businessAppId], cancellationToken);
        }
        return null;
    }
}

/// <summary>批量级联删除 Handler（源 remove(List)：集合外仍存在子菜单则拒绝，否则连带清理授权）</summary>
public sealed class DeleteSysMenuCascadeCommandHandler(
    ISysMenuRepository repository,
    ISysMenuReader reader,
    ISysBusinessAppRepository businessAppRepository)
    : ICommandHandler<DeleteSysMenuCascadeCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysMenuCascadeCommand command, CancellationToken cancellationToken)
    {
        if (command.MenuIds.Length == 0)
        {
            return null;
        }

        if (await reader.CountChildrenOutsideAsync(command.MenuIds, cancellationToken) > 0)
        {
            throw new ServiceWarnException("存在子菜单,不允许删除");
        }

        var menus = await repository.GetByIdsAsync(command.MenuIds, cancellationToken);
        var affectedAppIds = menus.Select(menu => menu.BusinessAppId).OfType<long>().ToArray();
        await repository.DeleteAsync(command.MenuIds, cancellationToken);
        await repository.DeleteRoleLinksAsync(command.MenuIds, cancellationToken);
        await SysBusinessAppMenuGuard.EnsurePublishedIntegrityAsync(businessAppRepository, reader,
            affectedAppIds, cancellationToken);
        return null;
    }
}
