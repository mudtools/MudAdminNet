using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 用户仓储实现（数据权限列 dept_id + create_by）。
/// sys_user_role / sys_user_post 随聚合维护；事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递；逻辑删除改 del_flag。
/// </summary>
public sealed class SysUserRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysUserRepository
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

    public async Task<long> CountVisibleAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var idArray = userIds as long[] ?? userIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var select = ScopedSelect().Where(a => idArray.Contains(a.UserId));
        select = await ApplyPermissionsAsync(select, ct);
        return await select.CountAsync(ct);
    }

    public async Task<long?> GetManagerIdAsync(long userId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.UserId == userId).FirstAsync(a => a.ManagerId, ct);

    public async Task<bool> ExistsByUserNameAsync(string userName, long? excludeId = null,
        CancellationToken ct = default)
        => await ExistsAsync(a => a.UserName == userName, excludeId, ct);

    public async Task<int> PurgeDeletedAsync(string userName, CancellationToken ct = default)
        => await fsql.Delete<SysUser>().DisableGlobalFilter()
            .Where(a => a.UserName == userName && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    public async Task<bool> ExistsByPhoneAsync(string phoneNumber, long? excludeId = null,
        CancellationToken ct = default)
        => await ExistsAsync(a => a.PhoneNumber == phoneNumber, excludeId, ct);

    public async Task<bool> ExistsByEmailAsync(string email, long? excludeId = null, CancellationToken ct = default)
        => await ExistsAsync(a => a.Email == email, excludeId, ct);

    public Task<bool> ExistsByEmployeeNoAsync(string employeeNo, long? excludeId = null,
        CancellationToken ct = default)
        => ExistsAsync(a => a.EmployeeNo == employeeNo, excludeId, ct);

    public async Task ReplaceDeptsAsync(long userId, IReadOnlyCollection<long> deptIds, long? primaryDeptId,
        CancellationToken ct = default)
    {
        var ids = (deptIds as long[] ?? deptIds.ToArray()).Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0 && primaryDeptId.HasValue)
        {
            throw new ServiceException("用户部门集合为空时不能指定主部门");
        }
        // 不变量：有部门集合必须有主部门，且主部门落在集合内（否则 sys_user.dept_id 与 is_primary 行漂移）
        if (ids.Length > 0 && primaryDeptId is null)
        {
            throw new ServiceException("指定部门集合时必须同时指定主部门");
        }
        if (primaryDeptId.HasValue && !ids.Contains(primaryDeptId.Value))
        {
            throw new ServiceException("主部门必须属于用户部门集合");
        }

        // 不变量：每个部门必须存在且未删除（逻辑删除已由全局过滤器排除）
        if (ids.Length > 0)
        {
            var existing = await fsql.Select<SysDept>().Where(a => ids.Contains(a.DeptId)).ToListAsync(a => a.DeptId, ct);
            if (existing.Count != ids.Length)
            {
                throw new ServiceException("用户所属部门不存在或已删除");
            }
        }

        var delete = fsql.Delete<SysUserDept>();
        await delete.Where(a => a.UserId == userId).ExecuteAffrowsAsync(ct);

        if (ids.Length > 0)
        {
            var rows = ids.Select(deptId => new SysUserDept
            {
                UserId = userId,
                DeptId = deptId,
                IsPrimary = deptId == primaryDeptId ? SysUserDept.PrimaryFlag : SysUserDept.SecondaryFlag
            }).ToArray();
            var insert = fsql.Insert(rows);
            await insert.ExecuteAffrowsAsync(ct);
        }

        // 同一写入点回写主部门冗余列，避免两处真相漂移
        var update = fsql.Update<SysUser>();
        await update.Where(a => a.UserId == userId).Set(a => a.DeptId, primaryDeptId).ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetDeptIdsAsync(long userId, CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysUserDept>()
            .Where(a => a.UserId == userId)
            .ToListAsync(a => new { a.DeptId, a.IsPrimary }, ct);
        return rows.OrderByDescending(r => r.IsPrimary == SysUserDept.PrimaryFlag)
            .ThenBy(r => r.DeptId)
            .Select(r => r.DeptId)
            .ToArray();
    }

    public async Task<long?> GetPrimaryDeptIdAsync(long userId, CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysUserDept>()
            .Where(a => a.UserId == userId && a.IsPrimary == SysUserDept.PrimaryFlag)
            .ToListAsync(a => a.DeptId, ct);
        return rows.Count == 0 ? null : rows[0];
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByDeptIdAsync(long deptId, bool includeChildren,
        CancellationToken ct = default)
    {
        if (deptId <= 0)
        {
            return [];
        }

        var scope = new List<long> { deptId };
        if (includeChildren)
        {
            // 祖先链定位后代部门，与目录查询同策略（不在表达式中嵌套子查询）
            var token = deptId.ToString(System.Globalization.CultureInfo.CurrentCulture);
            var descendants = await fsql.Select<SysDept>()
                .Where(a => a.Ancestors!.Contains(token))
                .ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);
            scope.AddRange(descendants
                .Where(row => row.Ancestors is not null
                              && row.Ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(token))
                .Select(row => row.DeptId));
        }

        var users = await fsql.Select<SysUserDept>()
            .Where(a => scope.Contains(a.DeptId))
            .ToListAsync(a => a.UserId, ct);
        return users.Distinct().ToArray();
    }

    public async Task AddAsync(SysUser entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysUser entity, CancellationToken ct = default)
    {
        // 按 Version 乐观锁 CAS（0 行 = 版本冲突或行不存在，由调用方转 ConcurrencyConflictException）
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await Update()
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
            .Set(a => a.EmployeeNo, entity.EmployeeNo)
            .Set(a => a.Version, nextVersion)
            .Where(a => a.UserId == entity.UserId && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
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
        var delete = fsql.Delete<SysUserPost>();
        await delete.Where(a => a.UserId == userId).ExecuteAffrowsAsync(ct);

        var rows = (postIds as long[] ?? postIds.ToArray())
            .Distinct()
            .Select(postId => new SysUserPost { UserId = userId, PostId = postId })
            .ToArray();
        if (rows.Length == 0)
        {
            return;
        }

        var insert = fsql.Insert(rows);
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

        var delete = fsql.Delete<SysUserRole>();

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

        var deletePost = fsql.Delete<SysUserPost>();
        await deletePost.Where(a => userArray.Contains(a.UserId)).ExecuteAffrowsAsync(ct);

        var deleteDept = fsql.Delete<SysUserDept>();
        await deleteDept.Where(a => userArray.Contains(a.UserId)).ExecuteAffrowsAsync(ct);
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

        var insert = fsql.Insert(rows);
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
        => fsql.Insert(entity);

    private IUpdate<SysUser> Update()
        => fsql.Update<SysUser>();

    private ISelect<SysUser> ScopedSelect()
        => fsql.Select<SysUser>();

    private ISelect<SysUserRole> ScopedSelectUserRole()
        => fsql.Select<SysUserRole>();

    private ISelect<SysUserPost> ScopedSelectUserPost()
        => fsql.Select<SysUserPost>();

    public async Task<IReadOnlyList<SysUserNameRow>> ListByUserNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default)
    {
        var names = userNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return [];
        }
        var rows = await ScopedSelect().Where(a => names.Contains(a.UserName)).ToListAsync(ct);
        return rows.Select(a => new SysUserNameRow(a.UserId, a.UserName, a.NickName, a.EmployeeNo, a.DeptId))
            .ToList();
    }

    public async Task<IReadOnlyList<SysUserNameRow>> ListByNickNamesAsync(IEnumerable<string> nickNames,
        CancellationToken ct = default)
    {
        var names = nickNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return [];
        }
        var rows = await ScopedSelect().Where(a => names.Contains(a.NickName)).ToListAsync(ct);
        return rows.Select(a => new SysUserNameRow(a.UserId, a.UserName, a.NickName, a.EmployeeNo, a.DeptId))
            .ToList();
    }

    public async Task<IReadOnlyList<SysUserNameRow>> ListByEmployeeNosAsync(IEnumerable<string> employeeNos,
        CancellationToken ct = default)
    {
        var nos = employeeNos.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (nos.Length == 0)
        {
            return [];
        }
        var rows = await ScopedSelect().Where(a => nos.Contains(a.EmployeeNo)).ToListAsync(ct);
        return rows.Select(a => new SysUserNameRow(a.UserId, a.UserName, a.NickName, a.EmployeeNo, a.DeptId))
            .ToList();
    }
}
