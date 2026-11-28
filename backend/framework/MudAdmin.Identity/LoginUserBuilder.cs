using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.Api.Contracts.Integration;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Identity;

/// <summary>
/// 登录用户构建服务（对应源 SysLoginService + LoginHelper 权限装配）：
/// 从 sys_user / sys_role / sys_menu / sys_dept / sys_post 装配 LoginUser（菜单权限、角色权限、数据权限角色映射）。
/// 菜单权限按会话客户端所属域过滤（三端权限码隔离），域真相源为 sys_client.domain。
/// 超管（userId 或 roleKey=superadmin）→ 权限集合置 *:*:*（源端语义）。
/// </summary>
public interface ILoginUserBuilder
{
    /// <param name="clientId">会话客户端标识（token 的 clientid claim，非 sys_client.client_key）。</param>
    Task<LoginUser?> BuildAsync(SysUser user, string? clientId, string? deviceType, CancellationToken ct = default);
}

public sealed class LoginUserBuilder(
    IFreeSql fsql,
    IClientInfo clientInfo,
    IIpLocationService ipLocation,
    IClientPolicyReader clientPolicyReader) : ILoginUserBuilder
{
    public async Task<LoginUser?> BuildAsync(SysUser user, string? clientId, string? deviceType, CancellationToken ct = default)
    {
        // 权限码按端过滤是安全边界：域只认已登记且启用的客户端，缺失/停用一律拒绝装配
        // （会话刷新路径据此撤销失效客户端的会话），禁止回退管理域。
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return null;
        }
        var policy = await clientPolicyReader.GetAsync(clientId, ct);
        if (policy is not { Enabled: true })
        {
            return null;
        }
        var domain = policy.Domain;

        var dept = user.DeptId is null
            ? null
            : await fsql.Select<SysDept>().Where(a => a.DeptId == user.DeptId).FirstAsync(ct);

        // 仅启用角色参与授权（停用即收权；del_flag 由全局过滤器负责）
        var roles = await fsql.Select<SysRole>()
            .Where(r => r.Status == SystemConstants.Normal)
            .Where(r => fsql.Select<SysUserRole>().Where(ur => ur.UserId == user.UserId && ur.RoleId == r.RoleId).Any())
            .ToListAsync(ct);

        var isAdmin = user.UserId == SystemConstants.SuperAdminUserId
                      || roles.Any(r => r.RoleKey == SystemConstants.SuperAdminRoleKey);

        var roleIds = roles.Select(r => r.RoleId).ToList();
        var menuPerms = new HashSet<string>();
        // 权限码 → 实际授予该菜单的角色子集（数据范围按此映射解析，禁止全角色摊派）
        var permRoleMap = new Dictionary<string, List<long>>();
        if (isAdmin)
        {
            menuPerms.Add(MudAdmin.SharedKernel.Security.PermissionConstants.AllPermission);
        }
        else if (roleIds.Count > 0)
        {
            // 菜单权限：启用角色关联的启用菜单中 perms 非空项（源 selectMenuPermsByUserId 语义），
            // 并只保留当前会话客户端所属域——跨域授权不进入本端会话，避免越权面扩大。
            var rows = await fsql.Select<SysRoleMenu, SysMenu>()
                .Where((rm, m) => rm.MenuId == m.MenuId
                                  && roleIds.Contains(rm.RoleId)
                                  && m.Status == SystemConstants.Normal
                                  && m.Domain == domain
                                  && m.Perms != null && m.Perms != "")
                .ToListAsync((rm, m) => new { rm.RoleId, m.Perms }, ct);
            foreach (var row in rows)
            {
                menuPerms.Add(row.Perms!);
                if (!permRoleMap.TryGetValue(row.Perms!, out var ids))
                {
                    permRoleMap[row.Perms!] = ids = [];
                }
                if (!ids.Contains(row.RoleId))
                {
                    ids.Add(row.RoleId);
                }
            }
        }

        var posts = await fsql.Select<SysPost>()
            .Where(p => fsql.Select<SysUserPost>().Where(up => up.UserId == user.UserId && up.PostId == p.PostId).Any())
            .ToListAsync(ct);

        var roleKeySet = isAdmin
            ? [SystemConstants.SuperAdminRoleKey]
            : roles.Select(r => r.RoleKey).ToHashSet();

        // 请求来源上下文（对应源 LoginHelper.fillRequestContext）：IP、归属地、浏览器、操作系统
        var ip = clientInfo.Ip;

        var loginUser = new LoginUser
        {
            UserId = user.UserId,
            DeptId = user.DeptId,
            DeptName = dept?.DeptName,
            DeptCategory = dept?.DeptCategory,
            UserType = user.UserType ?? "sys_user",
            Username = user.UserName,
            Nickname = user.NickName,
            LoginTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Ipaddr = ip,
            LoginLocation = ip is null ? null : ipLocation.Resolve(ip),
            Browser = clientInfo.Browser,
            Os = clientInfo.Os,
            ClientKey = clientId,
            DeviceType = deviceType,
            MenuPermission = menuPerms,
            RolePermission = roleKeySet,
            RoleId = roles.FirstOrDefault()?.RoleId,
            Roles = roles.Select(r => new RoleDto(r.RoleId, r.RoleName, r.RoleKey, r.DataScope, r.Status)).ToList(),
            Posts = posts.Select(p => new PostDto(p.PostId, p.PostCode ?? string.Empty, p.PostName ?? string.Empty)).ToList()
        };

        // 数据权限角色映射：权限码 → 实际授予该菜单的角色ID（源端 getDataScopeRoleMap 语义）；
        // 超管整体豁免数据权限，映射置空
        foreach (var (perm, ids) in permRoleMap)
        {
            loginUser.DataScopeRoleMap[perm] = ids;
        }

        return loginUser;
    }
}