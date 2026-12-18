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

/// <summary>角色菜单树 Handler（checkedKeys + 当前用户可见菜单树，按域裁剪）</summary>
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
/// 当前用户动态路由 Handler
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
