using Microsoft.AspNetCore.Identity;

using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// Identity 自定义 Store（对应源 sa-token + MyBatis-Plus；不新建 AspNet* 表，直接映射 sys_user/sys_role/sys_user_role）。
/// 仅实现凭证/用户管理所需接口（IUserStore/IUserPasswordStore/IUserRoleStore）。
/// </summary>
public class SysUserStore :
    IUserStore<SysUser>,
    IUserPasswordStore<SysUser>,
    IUserRoleStore<SysUser>
{
    private readonly IFreeSql _fsql;

    public SysUserStore(IFreeSql fsql)
    {
        _fsql = fsql;
    }

    #region IUserStore

    public async Task<IdentityResult> CreateAsync(SysUser user, CancellationToken cancellationToken)
    {
        try
        {
            await _fsql.Insert(user).ExecuteAffrowsAsync(cancellationToken);
            return IdentityResult.Success;
        }
        catch (Exception ex)
        {
            return IdentityResult.Failed(new IdentityError { Code = "Create", Description = ex.Message });
        }
    }

    public async Task<IdentityResult> UpdateAsync(SysUser user, CancellationToken cancellationToken)
    {
        try
        {
            await _fsql.Update<SysUser>()
                .SetSource(user)
                .IgnoreColumns(a => new { a.CreateBy, a.CreateDept, a.CreateTime, a.Password })
                .ExecuteAffrowsAsync(cancellationToken);
            return IdentityResult.Success;
        }
        catch (Exception ex)
        {
            return IdentityResult.Failed(new IdentityError { Code = "Update", Description = ex.Message });
        }
    }

    public async Task<IdentityResult> DeleteAsync(SysUser user, CancellationToken cancellationToken)
    {
        // 逻辑删除（del_flag='1'），与源端一致
        await _fsql.Update<SysUser>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.UserId == user.UserId)
            .ExecuteAffrowsAsync(cancellationToken);
        return IdentityResult.Success;
    }

    public Task<SysUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
        => _fsql.Select<SysUser>().Where(a => a.UserId == long.Parse(userId)).FirstAsync(cancellationToken);

    public Task<SysUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken)
        => _fsql.Select<SysUser>().Where(a => a.UserName == normalizedUserName).FirstAsync(cancellationToken);

    public Task<string> GetUserIdAsync(SysUser user, CancellationToken cancellationToken)
        => Task.FromResult(user.UserId.ToString());

    public Task<string?> GetUserNameAsync(SysUser user, CancellationToken cancellationToken)
        => Task.FromResult(user.UserName ?? string.Empty);

    public Task SetUserNameAsync(SysUser user, string? userName, CancellationToken cancellationToken)
    {
        user.UserName = userName ?? string.Empty;
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedUserNameAsync(SysUser user, CancellationToken cancellationToken)
        => Task.FromResult(user.UserName);

    public Task SetNormalizedUserNameAsync(SysUser user, string? normalizedName, CancellationToken cancellationToken)
        => Task.CompletedTask;

    #endregion

    #region IUserPasswordStore

    public Task SetPasswordHashAsync(SysUser user, string? passwordHash, CancellationToken cancellationToken)
    {
        user.Password = passwordHash;
        return Task.CompletedTask;
    }

    public Task<string?> GetPasswordHashAsync(SysUser user, CancellationToken cancellationToken)
        => Task.FromResult(user.Password);

    public Task<bool> HasPasswordAsync(SysUser user, CancellationToken cancellationToken)
        => Task.FromResult(!string.IsNullOrEmpty(user.Password));

    #endregion

    #region IUserRoleStore

    public async Task AddToRoleAsync(SysUser user, string roleName, CancellationToken cancellationToken)
    {
        var role = await _fsql.Select<SysRole>().Where(a => a.RoleKey == roleName).FirstAsync(cancellationToken);
        if (role is null)
        {
            return;
        }
        var exists = await _fsql.Select<SysUserRole>()
            .Where(a => a.UserId == user.UserId && a.RoleId == role.RoleId)
            .AnyAsync(cancellationToken);
        if (!exists)
        {
            await _fsql.Insert(new SysUserRole { UserId = user.UserId, RoleId = role.RoleId })
                .ExecuteAffrowsAsync(cancellationToken);
        }
    }

    public async Task RemoveFromRoleAsync(SysUser user, string roleName, CancellationToken cancellationToken)
    {
        await _fsql.Delete<SysUserRole>()
            .Where(a => a.UserId == user.UserId &&
                        _fsql.Select<SysRole>().Where(r => r.RoleKey == roleName).Any(r => r.RoleId == a.RoleId))
            .ExecuteAffrowsAsync(cancellationToken);
    }

    public async Task<IList<string>> GetRolesAsync(SysUser user, CancellationToken cancellationToken)
        => await _fsql.Select<SysRole>()
            .Where(r => _fsql.Select<SysUserRole>().Where(u => u.UserId == user.UserId && u.RoleId == r.RoleId).Any())
            .ToListAsync(r => r.RoleKey, cancellationToken);

    public Task<bool> IsInRoleAsync(SysUser user, string roleName, CancellationToken cancellationToken)
        => _fsql.Select<SysUserRole>()
            .Where(u => u.UserId == user.UserId &&
                        _fsql.Select<SysRole>().Where(r => r.RoleKey == roleName).Any(r => r.RoleId == u.RoleId))
            .AnyAsync(cancellationToken);

    public async Task<IList<SysUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken)
        => await _fsql.Select<SysUser>()
            .Where(u => _fsql.Select<SysUserRole>()
                .Where(ur => ur.UserId == u.UserId &&
                             _fsql.Select<SysRole>().Where(r => r.RoleKey == roleName).Any(r => r.RoleId == ur.RoleId))
                .Any())
            .ToListAsync(cancellationToken);

    #endregion

    public void Dispose() { }
}