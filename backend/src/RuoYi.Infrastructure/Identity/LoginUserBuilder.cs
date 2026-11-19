using RuoYi.Api.Contracts.Context;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Integration.IpLocation;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 登录用户构建服务（对应源 SysLoginService + LoginHelper 权限装配）：
/// 从 sys_user / sys_role / sys_menu / sys_dept / sys_post 装配 LoginUser（菜单权限、角色权限、数据权限角色映射）。
/// 超管（userId 或 roleKey=superadmin）→ 权限集合置 *:*:*（源端语义）。
/// </summary>
public interface ILoginUserBuilder
{
    Task<LoginUser?> BuildAsync(SysUser user, string? clientKey, string? deviceType, CancellationToken ct = default);
}

public sealed class LoginUserBuilder(
    IFreeSql fsql,
    IClientInfo clientInfo,
    IIpLocationService ipLocation) : ILoginUserBuilder
{
    public async Task<LoginUser?> BuildAsync(SysUser user, string? clientKey, string? deviceType, CancellationToken ct = default)
    {
        var dept = user.DeptId is null
            ? null
            : await fsql.Select<SysDept>().Where(a => a.DeptId == user.DeptId).FirstAsync(ct);

        // 仅启用角色参与授权（停用即收权；del_flag 由全局过滤器负责）
        var roles = await fsql.Select<SysRole>()
            .Where(r => r.Status == SystemConstants.NORMAL)
            .Where(r => fsql.Select<SysUserRole>().Where(ur => ur.UserId == user.UserId && ur.RoleId == r.RoleId).Any())
            .ToListAsync(ct);

        var isAdmin = user.UserId == SystemConstants.SUPER_ADMIN_USER_ID
                      || roles.Any(r => r.RoleKey == SystemConstants.SUPER_ADMIN_ROLE_KEY);

        var roleIds = roles.Select(r => r.RoleId).ToList();
        var menuPerms = new HashSet<string>();
        // 权限码 → 实际授予该菜单的角色子集（数据范围按此映射解析，禁止全角色摊派）
        var permRoleMap = new Dictionary<string, List<long>>();
        if (isAdmin)
        {
            menuPerms.Add(RuoYi.SharedKernel.Security.PermissionConstants.ALL_PERMISSION);
        }
        else if (roleIds.Count > 0)
        {
            // 菜单权限：启用角色关联的启用菜单中 perms 非空项（源 selectMenuPermsByUserId 语义）
            var rows = await fsql.Select<SysRoleMenu, SysMenu>()
                .Where((rm, m) => rm.MenuId == m.MenuId
                                  && roleIds.Contains(rm.RoleId)
                                  && m.Status == SystemConstants.NORMAL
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
            ? [SystemConstants.SUPER_ADMIN_ROLE_KEY]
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
            ClientKey = clientKey,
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