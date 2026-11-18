using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence.DataPermission;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 用户仓储实现（对应源 SysUserMapper；数据权限列 dept_id + create_by）。
/// sys_user_role / sys_user_post 随聚合维护；事务经 <see cref="DbSession"/> 显式传递；逻辑删除改 del_flag。
/// </summary>
public sealed class SysUserRepository(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ISysUserRepository
{
    private const string PermissionKey = "system:user:list";

    public async Task<SysUser?> GetAsync(long userId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.UserId == userId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysUser>> GetByIdsAsync(IReadOnlyCollection<long> userIds,
        CancellationToken ct = default)
    {
        var idArray = userIds as long[] ?? userIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.UserId)).ToListAsync(ct);
    }

    public async Task<SysUser?> GetByUserNameAsync(string userName, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.UserName == userName).FirstAsync(ct);

    public async Task<bool> IsVisibleAsync(long userId, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.UserId == userId);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.AnyAsync(ct);
    }

    public async Task<bool> ExistsByUserNameAsync(string userName, long? excludeId = null,
        CancellationToken ct = default)
        => await ExistsAsync(a => a.UserName == userName, excludeId, ct);

    public async Task<bool> ExistsByPhoneAsync(string phoneNumber, long? excludeId = null,
        CancellationToken ct = default)
        => await ExistsAsync(a => a.PhoneNumber == phoneNumber, excludeId, ct);

    public async Task<bool> ExistsByEmailAsync(string email, long? excludeId = null, CancellationToken ct = default)
        => await ExistsAsync(a => a.Email == email, excludeId, ct);

    public async Task AddAsync(SysUser entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysUser entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.DeptId, entity.DeptId)
            .Set(a => a.UserName, entity.UserName)
            .Set(a => a.NickName, entity.NickName)
            .Set(a => a.UserType, entity.UserType)
            .Set(a => a.Email, entity.Email)
            .Set(a => a.PhoneNumber, entity.PhoneNumber)
            .Set(a => a.Gender, entity.Gender)
            .Set(a => a.Avatar, entity.Avatar)
            .Set(a => a.Password, entity.Password)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.LoginIp, entity.LoginIp)
            .Set(a => a.LoginDate, entity.LoginDate)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.UserId == entity.UserId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var idArray = userIds as long[] ?? userIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.UserId))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetRoleIdsAsync(long userId, CancellationToken ct = default)
        => await ScopedSelectUserRole().Where(a => a.UserId == userId).ToListAsync(a => a.RoleId, ct);

    public async Task<IReadOnlyList<long>> GetPostIdsAsync(long userId, CancellationToken ct = default)
        => await ScopedSelectUserPost().Where(a => a.UserId == userId).ToListAsync(a => a.PostId, ct);

    public async Task ReplaceRolesAsync(long userId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        await RemoveRolesAsync([userId], null, ct);
        await InsertRolesAsync(userId, roleIds, ct);
    }

    public async Task ReplacePostsAsync(long userId, IReadOnlyCollection<long> postIds, CancellationToken ct = default)
    {
        var delete = session.Transaction is null
            ? fsql.Delete<SysUserPost>()
            : session.Transaction.Delete<SysUserPost>();
        await delete.Where(a => a.UserId == userId).ExecuteAffrowsAsync(ct);

        var rows = (postIds as long[] ?? postIds.ToArray())
            .Distinct()
            .Select(postId => new SysUserPost { UserId = userId, PostId = postId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = session.Transaction is null ? fsql.Insert(rows) : session.Transaction.Insert(rows);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public Task AddRolesAsync(long userId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
        => InsertRolesAsync(userId, roleIds, ct);

    public async Task<int> RemoveRolesAsync(IReadOnlyCollection<long> userIds, IReadOnlyCollection<long>? roleIds,
        CancellationToken ct = default)
    {
        var userArray = userIds as long[] ?? userIds.ToArray();
        if (userArray.Length == 0)
        {
            return 0;
        }

        var delete = session.Transaction is null
            ? fsql.Delete<SysUserRole>()
            : session.Transaction.Delete<SysUserRole>();

        var query = delete.Where(a => userArray.Contains(a.UserId));
        if (roleIds is { Count: > 0 })
        {
            var roleArray = roleIds as long[] ?? roleIds.ToArray();
            query = query.Where(a => roleArray.Contains(a.RoleId));
        }
        return await query.ExecuteAffrowsAsync(ct);
    }

    public async Task DeleteLinksAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var userArray = userIds as long[] ?? userIds.ToArray();
        if (userArray.Length == 0)
        {
            return;
        }

        await RemoveRolesAsync(userArray, null, ct);

        var delete = session.Transaction is null
            ? fsql.Delete<SysUserPost>()
            : session.Transaction.Delete<SysUserPost>();
        await delete.Where(a => userArray.Contains(a.UserId)).ExecuteAffrowsAsync(ct);
    }

    private async Task InsertRolesAsync(long userId, IReadOnlyCollection<long> roleIds, CancellationToken ct)
    {
        var rows = (roleIds as long[] ?? roleIds.ToArray())
            .Distinct()
            .Select(roleId => new SysUserRole { UserId = userId, RoleId = roleId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = session.Transaction is null ? fsql.Insert(rows) : session.Transaction.Insert(rows);
        await insert.ExecuteAffrowsAsync(ct);
    }

    private async Task<bool> ExistsAsync(System.Linq.Expressions.Expression<Func<SysUser, bool>> predicate,
        long? excludeId, CancellationToken ct)
    {
        var select = ScopedSelect().Where(predicate);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.UserId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    private Task<ISelect<SysUser>> ApplyPermissionsAsync(ISelect<SysUser> select, CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, PermissionKey, ct);

    private IInsert<SysUser> Insert(SysUser entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysUser> Update()
        => session.Transaction is null ? fsql.Update<SysUser>() : session.Transaction.Update<SysUser>();

    private ISelect<SysUser> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysUser>() : session.Transaction.Select<SysUser>();

    private ISelect<SysUserRole> ScopedSelectUserRole()
        => session.Transaction is null ? fsql.Select<SysUserRole>() : session.Transaction.Select<SysUserRole>();

    private ISelect<SysUserPost> ScopedSelectUserPost()
        => session.Transaction is null ? fsql.Select<SysUserPost>() : session.Transaction.Select<SysUserPost>();
}
