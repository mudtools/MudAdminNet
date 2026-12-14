using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 登录账号数据端口实现（原 Identity 内直连 FreeSql 的查询/回写迁移至此）：
/// 认证流程所需的 sys_user / sys_social / 权限装配读取统一收敛在持久化适配器，
/// 逻辑删除由 del_flag 全局过滤器自动排除，事务随当前工作单元传递。
/// </summary>
public sealed class LoginUserStore(IFreeSql fsql) : ILoginUserStore
{
    public Task<LoginAccount?> FindByUserNameAsync(string userName, CancellationToken ct = default)
        => FindAsync(a => a.UserName == userName, ct);

    public Task<LoginAccount?> FindByPhoneNumberAsync(string phoneNumber, CancellationToken ct = default)
        => FindAsync(a => a.PhoneNumber == phoneNumber, ct);

    public Task<LoginAccount?> FindByEmailAsync(string email, CancellationToken ct = default)
        => FindAsync(a => a.Email == email, ct);

    public async Task<LoginSocialBinding> FindBySocialAuthIdAsync(string authId,
        CancellationToken ct = default)
    {
        var social = await fsql.Select<SysSocial>()
            .Where(a => a.AuthId == authId)
            .FirstAsync(ct);
        return social is null
            ? new LoginSocialBinding(false, null)
            : new LoginSocialBinding(true, await GetAsync(social.UserId, ct));
    }

    public async Task<LoginSocialBinding> FindBySocialOpenIdAsync(string openId, string source,
        CancellationToken ct = default)
    {
        // 与源端一致：同 openid 可能多次绑定，取最新一条
        var social = await fsql.Select<SysSocial>()
            .Where(a => a.OpenId == openId && a.Source == source)
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
        return social is null
            ? new LoginSocialBinding(false, null)
            : new LoginSocialBinding(true, await GetAsync(social.UserId, ct));
    }

    public Task<LoginAccount?> GetAsync(long userId, CancellationToken ct = default)
        => FindAsync(a => a.UserId == userId, ct);

    public async Task<LoginUserGrants> GetGrantsAsync(long userId, long? deptId,
        CancellationToken ct = default)
    {
        var dept = deptId is null
            ? null
            : await fsql.Select<SysDept>().Where(a => a.DeptId == deptId).FirstAsync(ct);

        // 仅启用角色参与授权（停用即收权；del_flag 由全局过滤器负责）
        var roles = await fsql.Select<SysRole>()
            .Where(r => r.Status == SystemConstants.Normal)
            .Where(r => fsql.Select<SysUserRole>().Where(ur => ur.UserId == userId && ur.RoleId == r.RoleId).Any())
            .ToListAsync(ct);

        var posts = await fsql.Select<SysPost>()
            .Where(p => fsql.Select<SysUserPost>().Where(up => up.UserId == userId && up.PostId == p.PostId).Any())
            .ToListAsync(ct);

        // 部门集合取自 sys_user_dept（主部门置首）；关联表无记录时以主部门列兜底，避免集合视图空洞
        var deptRows = await fsql.Select<SysUserDept>()
            .Where(a => a.UserId == userId)
            .ToListAsync(a => new { a.DeptId, a.IsPrimary }, ct);
        var deptIds = deptRows.Count > 0
            ? deptRows.OrderByDescending(r => r.IsPrimary == SysUserDept.PrimaryFlag)
                .ThenBy(r => r.DeptId)
                .Select(r => r.DeptId)
                .ToArray()
            : (deptId.HasValue ? [deptId.Value] : []);

        return new LoginUserGrants(
            dept?.DeptName,
            dept?.DeptCategory,
            roles.Select(r => new LoginRole(r.RoleId, r.RoleName, r.RoleKey, r.DataScope, r.Status)).ToList(),
            posts.Select(p => new LoginPost(p.PostId, p.PostCode ?? string.Empty, p.PostName ?? string.Empty)).ToList(),
            deptIds);
    }

    public async Task<IReadOnlyList<LoginPermissionGrant>> GetPermissionsAsync(
        IReadOnlyCollection<long> roleIds, string domain, CancellationToken ct = default)
    {
        if (roleIds.Count == 0)
        {
            return [];
        }

        var ids = roleIds.ToList();
        var rows = await fsql.Select<SysRoleMenu, SysMenu>()
            .Where((rm, m) => rm.MenuId == m.MenuId
                              && ids.Contains(rm.RoleId)
                              && m.Status == SystemConstants.Normal
                              && m.Domain == domain
                              && m.Perms != null && m.Perms != "")
            .ToListAsync((rm, m) => new { rm.RoleId, m.Perms }, ct);
        return rows.Select(row => new LoginPermissionGrant(row.Perms!, row.RoleId)).ToList();
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByRoleIdAsync(long roleId,
        CancellationToken ct = default)
        => await fsql.Select<SysUserRole>().Where(a => a.RoleId == roleId).ToListAsync(a => a.UserId, ct);

    public async Task RecordLoginAsync(long userId, string? ip, CancellationToken ct = default)
    {
        await fsql.Update<SysUser>()
            .Where(a => a.UserId == userId)
            .Set(a => a.LoginIp, ip)
            .Set(a => a.LoginDate, DateTime.UtcNow)
            .ExecuteAffrowsAsync(ct);
    }

    private async Task<LoginAccount?> FindAsync(Expression<Func<SysUser, bool>> predicate,
        CancellationToken ct)
    {
        var user = await fsql.Select<SysUser>().Where(predicate).FirstAsync(ct);
        return user is null
            ? null
            : new LoginAccount(user.UserId, user.UserName, user.NickName, user.DeptId, user.UserType,
                user.Password, user.Status);
    }
}
