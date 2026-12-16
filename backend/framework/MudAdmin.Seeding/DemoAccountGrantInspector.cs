using FreeSql;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Seeding;

/// <summary>共享演示账号的授权快照（启动守卫与安装自检共用同一口径）。</summary>
/// <param name="AccountExists">共享账号是否存在（含已逻辑删除行）。</param>
/// <param name="IsSuperAdmin">账号是否持有超级管理员角色（启用中）：等价于拥有全部权限，必然越界。</param>
/// <param name="GrantedPerms">账号全部启用角色当前有效授权的菜单权限码（去空白去重）。</param>
public sealed record DemoAccountGrantSnapshot(
    bool AccountExists,
    bool IsSuperAdmin,
    IReadOnlyList<string> GrantedPerms);

/// <summary>
/// 公网演示站点共享账号授权读取：按<b>账号实际持有的全部启用角色</b>求授权并集，
/// 而不是只看演示管理员角色——只按单一角色扫描会漏掉“给共享账号追加其他角色”的误授权。
/// 与 <c>LoginUserStore.GetPermissionsAsync</c> 同口径：仅启用角色、仅正常状态菜单、仅非空权限码。
/// </summary>
public static class DemoAccountGrantInspector
{
    /// <summary>读取快照；账号不存在时返回 AccountExists=false（守卫跳过、安装自检另行判断残留）。</summary>
    public static async Task<DemoAccountGrantSnapshot> InspectAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var accountExists = await fsql.Select<SysUser>()
            .DisableGlobalFilter()
            .Where(user => user.UserId == SystemConstants.DemoAccountUserId)
            .AnyAsync(cancellationToken);
        if (!accountExists)
        {
            return new DemoAccountGrantSnapshot(false, false, []);
        }

        var roleIds = await fsql.Select<SysUserRole>()
            .Where(userRole => userRole.UserId == SystemConstants.DemoAccountUserId)
            .ToListAsync(userRole => userRole.RoleId, cancellationToken);
        if (roleIds.Count == 0)
        {
            return new DemoAccountGrantSnapshot(true, false, []);
        }

        var roles = await fsql.Select<SysRole>()
            .Where(role => roleIds.Contains(role.RoleId) && role.Status == SystemConstants.Normal)
            .ToListAsync(role => new { role.RoleId, role.RoleKey }, cancellationToken);
        if (roles.Count == 0)
        {
            return new DemoAccountGrantSnapshot(true, false, []);
        }

        var isSuperAdmin = roles.Any(role =>
            string.Equals(role.RoleKey, SystemConstants.SuperAdminRoleKey, StringComparison.Ordinal));
        if (isSuperAdmin)
        {
            // 超管等价全权限，无需再查菜单授权即可判定越界
            return new DemoAccountGrantSnapshot(true, true, []);
        }

        var grantedRoleIds = roles.Select(role => role.RoleId).ToList();
        var menuIds = await fsql.Select<SysRoleMenu>()
            .Where(roleMenu => grantedRoleIds.Contains(roleMenu.RoleId))
            .Distinct()
            .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);
        if (menuIds.Count == 0)
        {
            return new DemoAccountGrantSnapshot(true, false, []);
        }

        var grantedPerms = (await fsql.Select<SysMenu>()
                .Where(menu => menuIds.Contains(menu.MenuId) && menu.Status == SystemConstants.Normal)
                .ToListAsync(menu => menu.Perms, cancellationToken))
            .Where(perms => !string.IsNullOrWhiteSpace(perms))
            .Select(perms => perms!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new DemoAccountGrantSnapshot(true, false, grantedPerms);
    }
}
