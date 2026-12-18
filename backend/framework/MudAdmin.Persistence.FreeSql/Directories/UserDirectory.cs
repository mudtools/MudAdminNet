using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录的用户类读取：用户分页/下拉、名称与部门映射回填、按角色/部门/岗位解析用户、启用用户计数。
/// 逻辑删除由 del_flag 全局过滤器自动排除。
/// </summary>
public sealed class UserDirectory(IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope,
    RoleDirectory roles)
{
    public Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.UserName.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.NickName.Contains(name!))
            .WhereIf(deptId.HasValue, a => a.DeptId == deptId!.Value);

        return PageUsersAsync(select, pageNum, pageSize, ct);
    }

    public async Task<DirectoryPage> ListUsersInScopeAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, string? permissionKey = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.UserName.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.NickName.Contains(name!))
            .WhereIf(deptId.HasValue, a => a.DeptId == deptId!.Value);
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, permissionKey, ct);
        return await PageUsersAsync(select, pageNum, pageSize, ct);
    }

    /// <summary>用户分页投影（未裁剪/已裁剪查询共用，避免两处重复分页逻辑）</summary>
    private static async Task<DirectoryPage> PageUsersAsync(ISelect<SysUser> select, int pageNum, int pageSize,
        CancellationToken ct)
    {
        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.UserId)
            .Skip(Math.Max(pageNum - 1, 0) * pageSize)
            .Take(pageSize)
            .ToListAsync(a => new DirectoryItem(a.UserId, a.UserName, a.NickName, a.DeptId, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<DirectoryUserOptionPage> ListWorkflowUserOptionsAsync(string? code, string? name,
        long? deptId, int pageNum, int pageSize, CancellationToken ct = default)
    {
        var user = currentUser.LoginUser;
        if (user is null || (!currentUser.IsAdmin && user.Roles.Count == 0))
        {
            return new DirectoryUserOptionPage(0, []);
        }

        var select = fsql.Select<SysUser>()
            .Where(a => a.Status == SystemConstants.Normal)
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.UserName.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.NickName.Contains(name!));
        if (deptId.HasValue)
        {
            var deptIds = await DeptTreeHelper.GetSelfAndChildIdsAsync(fsql, deptId.Value, ct);
            select = select.Where(a => a.DeptId.HasValue && deptIds.Contains(a.DeptId.Value));
        }

        // 权限码只用于复用既有角色数据范围映射，不是 system:user:list 接口授权门禁。
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", ct);
        var number = Math.Max(1, pageNum);
        var size = Math.Clamp(pageSize, 1, 100);
        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.UserId)
            .Skip((number - 1) * size)
            .Take(size)
            .ToListAsync(a => new DirectoryUserOption(a.UserId, a.UserName, a.NickName, a.DeptId), ct);
        return new DirectoryUserOptionPage(total, items);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new { a.UserId, a.NickName }, ct);
        return rows.ToDictionary(row => row.UserId, row => row.NickName);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetUserCodesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new { a.UserId, a.UserName }, ct);
        return rows.ToDictionary(row => row.UserId, row => row.UserName);
    }

    public async Task<IReadOnlyDictionary<long, long>> GetUserDeptIdMapAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, long>();
        }

        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId) && a.DeptId != null)
            .ToListAsync(a => new { a.UserId, a.DeptId }, ct);
        return rows.ToDictionary(row => row.UserId, row => row.DeptId!.Value);
    }

    public async Task<IReadOnlyList<long>> GetEnabledUserIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.UserId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        var idArray = roleIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUserRole>()
            .Where(a => idArray.Contains(a.RoleId))
            .ToListAsync(a => a.UserId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByDeptIdsAsync(IReadOnlyCollection<long> deptIds,
        bool includeChildren, CancellationToken ct = default)
    {
        var idArray = deptIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var deptScope = idArray.ToList();
        if (includeChildren)
        {
            // 与自身 + 后代展开同一口径（DeptTreeHelper），避免逐部门各写一套 find_in_set
            foreach (var deptId in idArray)
            {
                deptScope.AddRange(await DeptTreeHelper.GetSelfAndChildIdsAsync(fsql, deptId, ct));
            }
        }

        var scope = deptScope.Distinct().ToArray();
        var users = await fsql.Select<SysUser>()
            .Where(a => a.DeptId.HasValue && scope.Contains(a.DeptId!.Value))
            .ToListAsync(a => a.UserId, ct);
        return users.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, int>> CountEnabledUsersByDeptIdsAsync(
        IReadOnlyCollection<long> deptIds, CancellationToken ct = default)
    {
        var idArray = deptIds.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, int>();
        }

        // 一次取全量部门祖先链 + 一次取各启用用户所属部门，避免逐部门递归查询（部门表规模有限）
        var depts = await fsql.Select<SysDept>()
            .ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);
        var chains = depts.Select(row => (row.DeptId, row.Ancestors)).ToArray();
        var userCounts = await fsql.Select<SysUser>()
            .Where(a => a.DeptId.HasValue && a.Status == SystemConstants.Normal)
            .GroupBy(a => a.DeptId)
            .ToListAsync(g => new { DeptId = g.Key, Count = g.Count() }, ct);
        var countMap = userCounts
            .Where(row => row.DeptId.HasValue)
            .ToDictionary(row => row.DeptId!.Value, row => row.Count);

        var result = new Dictionary<long, int>();
        foreach (var deptId in idArray)
        {
            var subtree = DeptTreeHelper.ResolveSubtreeIds(chains, deptId);
            result[deptId] = subtree.Sum(id => countMap.GetValueOrDefault(id));
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<long, int>> CountUsersByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        var idArray = roleIds.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, int>();
        }

        var members = await fsql.Select<SysUserRole>()
            .Where(a => idArray.Contains(a.RoleId))
            .ToListAsync(a => new { a.RoleId, a.UserId }, ct);
        var userIds = members.Select(row => row.UserId).Distinct().ToArray();
        IReadOnlyList<long> enabledUsers = [];
        if (userIds.Length > 0)
        {
            enabledUsers = await fsql.Select<SysUser>()
                .Where(a => userIds.Contains(a.UserId) && a.Status == SystemConstants.Normal)
                .ToListAsync(a => a.UserId, ct);
        }

        var enabledSet = enabledUsers.ToHashSet();

        return members
            .Where(row => enabledSet.Contains(row.UserId))
            .GroupBy(row => row.RoleId)
            .ToDictionary(group => group.Key, group => group.Select(row => row.UserId).Distinct().Count());
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByPostIdsAsync(IReadOnlyCollection<long> postIds,
        CancellationToken ct = default)
    {
        var idArray = postIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUserPost>()
            .Where(a => idArray.Contains(a.PostId))
            .ToListAsync(a => a.UserId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyList<long>> GetUserRoleIdsAsync(long userId, CancellationToken ct = default)
    {
        if (!(await GetEnabledUserIdsAsync([userId], ct)).Contains(userId))
        {
            return [];
        }
        var assigned = await fsql.Select<SysUserRole>()
            .Where(a => a.UserId == userId)
            .ToListAsync(a => a.RoleId, ct);
        return assigned.Count == 0
            ? []
            : await roles.GetEnabledRoleIdsAsync(assigned, ct);
    }

    public Task<long?> GetUserDeptIdAsync(long userId, CancellationToken ct = default)
        => fsql.Select<SysUser>().Where(a => a.UserId == userId).FirstAsync(a => a.DeptId, ct);

    public Task<long?> GetUserManagerIdAsync(long userId, CancellationToken ct = default)
        => fsql.Select<SysUser>().Where(a => a.UserId == userId).FirstAsync(a => a.ManagerId, ct);
}
