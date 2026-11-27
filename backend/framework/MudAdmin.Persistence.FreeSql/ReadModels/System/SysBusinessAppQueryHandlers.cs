using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>业务应用分页查询：基础字段一次查出，菜单与可见范围按当前页批量回填。</summary>
public sealed class GetSysBusinessAppPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysBusinessAppPageQuery, PageResult<SysBusinessAppVo>>
{
    public async ValueTask<PageResult<SysBusinessAppVo>> Handle(GetSysBusinessAppPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysBusinessApp>()
            .WhereIf(!string.IsNullOrEmpty(query.Code), a => a.Code.Contains(query.Code!))
            .WhereIf(!string.IsNullOrEmpty(query.Name), a => a.Name.Contains(query.Name!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.Code.Contains(query.Keyword!) || a.Name.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.Id)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        var voList = rows.Select(SysBusinessAppMapping.Map).ToList();
        await SysBusinessAppMapping.FillAsync(fsql, voList, cancellationToken, includeScopes: true, includeMenus: true);
        return PageResult.Build(voList, total);
    }
}

/// <summary>业务应用详情：包含可见范围和当前归属菜单。</summary>
public sealed class GetSysBusinessAppQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysBusinessAppQuery, SysBusinessAppVo?>
{
    public async ValueTask<SysBusinessAppVo?> Handle(GetSysBusinessAppQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysBusinessApp>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = SysBusinessAppMapping.Map(entity);
        await SysBusinessAppMapping.FillAsync(fsql, [vo], cancellationToken, includeScopes: true, includeMenus: true);
        return vo;
    }
}

/// <summary>
/// 我的应用：已发布 + 可见范围命中 + 角色菜单交集后仍有可用菜单才返回；
/// 入口只取完整目录链下的 C 型菜单，按完整路径稳定排序。
/// </summary>
public sealed class GetMySysBusinessAppsQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetMySysBusinessAppsQuery, IReadOnlyList<SysBusinessAppVo>>
{
    public async ValueTask<IReadOnlyList<SysBusinessAppVo>> Handle(GetMySysBusinessAppsQuery query,
        CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var apps = await fsql.Select<SysBusinessApp>()
            .Where(a => a.Status == SysBusinessAppStatuses.Published)
            .OrderBy(a => a.Name)
            .ToListAsync(cancellationToken);
        if (apps.Count == 0)
        {
            return [];
        }

        var appIds = apps.Select(a => a.Id).ToArray();
        var scopes = await fsql.Select<SysBusinessAppScope>()
            .Where(a => appIds.Contains(a.BusinessAppId))
            .ToListAsync(cancellationToken);
        var visible = await BusinessAppVisibility.ResolveVisibleAppIdsAsync(fsql, userId, apps, scopes,
            cancellationToken);
        if (visible.Count == 0)
        {
            return [];
        }

        var authorizedMenus = await BusinessAppVisibility.ResolveAuthorizedMenusAsync(fsql, currentUser.IsAdmin,
            userId, cancellationToken);
        var isApp = string.Equals(currentUser.LoginUser?.DeviceType, "app", StringComparison.OrdinalIgnoreCase);
        // 同时读取正常目录祖先；应用目录本身并不构成有效入口。
        var menus = await fsql.Select<SysMenu>()
            .Where(a => a.Domain == SysMenuDomains.Biz && a.Status == SystemConstants.Normal)
            .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
            .ToListAsync(cancellationToken);
        var menuById = menus.ToDictionary(menu => menu.MenuId);
        var entries = SysBusinessAppEntryResolver.Resolve(menus);

        var result = new List<SysBusinessAppVo>();
        foreach (var app in apps.Where(app => visible.Contains(app.Id)))
        {
            var entry = entries.FirstOrDefault(candidate =>
                menuById[candidate.MenuId].BusinessAppId == app.Id
                && (!isApp || candidate.Mobile)
                && (authorizedMenus is null || authorizedMenus.Contains(candidate.MenuId)));
            if (entry is null)
            {
                continue;
            }

            var vo = SysBusinessAppMapping.Map(app);
            vo.CanEnter = true;
            vo.Entry = new SysBusinessAppEntryVo
            {
                MenuId = entry.MenuId,
                MenuName = entry.MenuName,
                Path = entry.Path,
                Component = entry.Component,
                Mobile = entry.Mobile
            };
            result.Add(vo);
        }

        return result;
    }
}

/// <summary>业务应用 DTO 映射与批量回填。</summary>
internal static class SysBusinessAppMapping
{
    public static SysBusinessAppVo Map(SysBusinessApp a) => new()
    {
        Id = a.Id,
        Code = a.Code,
        Name = a.Name,
        OwnerUserId = a.OwnerUserId,
        Status = a.Status,
        Description = a.Description,
        CreateTime = a.CreateTime,
        UpdateTime = a.UpdateTime,
        Version = a.Version
    };

    public static async Task FillAsync(IFreeSql fsql, IReadOnlyCollection<SysBusinessAppVo> apps,
        CancellationToken ct, bool includeScopes, bool includeMenus)
    {
        if (apps.Count == 0)
        {
            return;
        }

        var ids = apps.Select(a => a.Id).ToArray();
        if (includeScopes)
        {
            var scopes = await fsql.Select<SysBusinessAppScope>()
                .Where(a => ids.Contains(a.BusinessAppId))
                .ToListAsync(ct);
            var byApp = scopes.GroupBy(a => a.BusinessAppId)
                .ToDictionary(g => g.Key, g => g.ToList());
            foreach (var app in apps)
            {
                app.Scopes = byApp.TryGetValue(app.Id, out var list)
                    ? list.Select(scope => new SysBusinessAppScopeVo
                    {
                        BusinessAppId = scope.BusinessAppId,
                        ScopeType = scope.ScopeType,
                        ScopeId = scope.ScopeId
                    }).ToList()
                    : [];
            }
        }

        if (includeMenus)
        {
            var menus = await fsql.Select<SysMenu>()
                .Where(a => a.BusinessAppId != null && ids.Contains(a.BusinessAppId.Value))
                .Where(a => a.MenuType == SystemConstants.TypeDir || a.MenuType == SystemConstants.TypeMenu)
                .ToListAsync(ct);
            var byApp = menus.GroupBy(a => a.BusinessAppId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(m => m.MenuId).ToList());
            foreach (var app in apps)
            {
                app.MenuIds = byApp.TryGetValue(app.Id, out var menuIds) ? menuIds : [];
            }
        }
    }
}

/// <summary>业务应用可见性判定（我的应用、入口权限共用）：范围包含 All/角色/部门树/用户。</summary>
internal static class BusinessAppVisibility
{
    /// <summary>返回当前用户可见的已发布应用 ID；超管同样受业务范围约束。</summary>
    public static async Task<HashSet<long>> ResolveVisibleAppIdsAsync(IFreeSql fsql,
        long userId, IReadOnlyCollection<SysBusinessApp> apps, IReadOnlyCollection<SysBusinessAppScope> scopes,
        CancellationToken ct)
    {
        var appIds = apps.Select(app => app.Id).ToHashSet();
        var assignedRoleIds = await fsql.Select<SysUserRole>().Where(a => a.UserId == userId)
            .ToListAsync(a => a.RoleId, ct);
        var roleIds = assignedRoleIds.Count == 0
            ? []
            : await fsql.Select<SysRole>()
                .Where(a => assignedRoleIds.Contains(a.RoleId) && a.Status == SystemConstants.Normal)
                .ToListAsync(a => a.RoleId, ct);
        var deptIds = await ResolveDeptChainAsync(fsql, userId, ct);

        // All 只对范围记录所属应用生效；陈旧范围记录也不能扩大本次已发布应用集合。
        return scopes
            .Where(scope => appIds.Contains(scope.BusinessAppId))
            .Where(scope => scope.ScopeType switch
            {
                SysBusinessAppScopeTypes.All => true,
                SysBusinessAppScopeTypes.User => scope.ScopeId == userId,
                SysBusinessAppScopeTypes.Role => roleIds.Contains(scope.ScopeId),
                SysBusinessAppScopeTypes.Dept => deptIds.Contains(scope.ScopeId),
                _ => false
            })
            .Select(scope => scope.BusinessAppId)
            .ToHashSet();
    }

    /// <summary>返回角色授权菜单 ID；超管返回 null 表示不限制。</summary>
    public static async Task<HashSet<long>?> ResolveAuthorizedMenusAsync(IFreeSql fsql, bool isAdmin,
        long userId, CancellationToken ct)
    {
        if (isAdmin)
        {
            return null;
        }

        var roleIds = await fsql.Select<SysUserRole>().Where(a => a.UserId == userId)
            .ToListAsync(a => a.RoleId, ct);
        if (roleIds.Count == 0)
        {
            return [];
        }
        var normalRoleIds = await fsql.Select<SysRole>()
            .Where(a => roleIds.Contains(a.RoleId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.RoleId, ct);
        if (normalRoleIds.Count == 0)
        {
            return [];
        }
        return (await fsql.Select<SysRoleMenu>()
                .Where(a => normalRoleIds.Contains(a.RoleId))
                .Distinct()
                .ToListAsync(a => a.MenuId, ct))
            .ToHashSet();
    }

    private static async Task<HashSet<long>> ResolveDeptChainAsync(IFreeSql fsql, long userId, CancellationToken ct)
    {
        var deptId = await fsql.Select<SysUser>().Where(a => a.UserId == userId).ToOneAsync(a => a.DeptId, ct);
        var result = new HashSet<long>();
        if (deptId is not { } current || current <= 0)
        {
            return result;
        }

        result.Add(current);
        var ancestors = await fsql.Select<SysDept>().Where(a => a.DeptId == current).ToOneAsync(a => a.Ancestors, ct);
        if (!string.IsNullOrWhiteSpace(ancestors))
        {
            foreach (var part in ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (long.TryParse(part, out var id) && id > 0)
                {
                    result.Add(id);
                }
            }
        }
        return result;
    }
}
