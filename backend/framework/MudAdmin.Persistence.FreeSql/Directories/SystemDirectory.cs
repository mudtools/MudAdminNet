using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录只读实现
/// 用 ISelect 表达式读取 sys_user/sys_role/sys_post/sys_dept，事务随当前工作单元传递，
/// 逻辑删除由 del_flag 全局过滤器自动排除。
/// </summary>
public sealed class SystemDirectory(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISystemDirectory
{
    public async Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysDept>()
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(a => new DirectoryDept(a.DeptId, a.ParentId, a.DeptName, a.OrderNum), ct);
        return rows;
    }

    public async Task<IReadOnlyList<DirectoryDept>> GetScopedDeptsAsync(string? permissionKey = null,
        CancellationToken ct = default)
    {
        // 复用 sys_dept 列表的数据权限拦截（docs/需求说明-01-系统基础设施.md）：只声明部门列，
        // 因此"仅本人"类范围退化为 1=0（使用者看不到他人部门，符合预期）。
        var select = fsql.Select<SysDept>()
            .Where(a => a.Status == SystemConstants.Normal)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum);
        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId,
            permissionKey, ct);
        return await select.ToListAsync(a => new DirectoryDept(a.DeptId, a.ParentId, a.DeptName, a.OrderNum), ct);
    }

    public async Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.UserName.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.NickName.Contains(name!));
        select = await ApplyDeptFilterAsync(select, deptId, ct);

        return await PageUsersAsync(select, pageNum, pageSize, ct);
    }

    public async Task<DirectoryPage> ListUsersInScopeAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, string? permissionKey = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.UserName.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.NickName.Contains(name!));
        select = await ApplyDeptFilterAsync(select, deptId, ct);
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, permissionKey, ct);
        return await PageUsersAsync(select, pageNum, pageSize, ct);
    }

    /// <summary>
    /// 部门筛选统一走关联表（含兼职），避免在主表 dept_id 上精确匹配导致漏人；
    /// 应用层展开为 id 集合，不在表达式中嵌套子查询。
    /// </summary>
    private async Task<ISelect<SysUser>> ApplyDeptFilterAsync(ISelect<SysUser> select, long? deptId,
        CancellationToken ct)
    {
        if (!deptId.HasValue)
        {
            return select;
        }

        var userIds = await GetUserIdsByDeptIdsAsync([deptId.Value], includeChildren: false, ct);
        return select.Where(a => userIds.Contains(a.UserId));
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
            var userIds = await GetUserIdsByDeptIdsAsync([deptId.Value], includeChildren: true, ct);
            select = select.Where(a => userIds.Contains(a.UserId));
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

    public async Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var select = fsql.Select<SysRole>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.RoleKey.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.RoleName.Contains(name!));

        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.RoleSort)
            .Skip(Math.Max(pageNum - 1, 0) * pageSize)
            .Take(pageSize)
            .ToListAsync(a => new DirectoryItem(a.RoleId, a.RoleKey, a.RoleName, null, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<DirectoryPage> ListPostsAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
    {
        var select = fsql.Select<SysPost>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.PostCode.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.PostName.Contains(name!))
            .WhereIf(deptId.HasValue, a => a.DeptId == deptId!.Value);

        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.PostSort)
            .Skip(Math.Max(pageNum - 1, 0) * pageSize)
            .Take(pageSize)
            .ToListAsync(a => new DirectoryItem(a.PostId, a.PostCode, a.PostName, a.DeptId, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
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
        var idArray = ids as long[] ?? [.. ids];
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
        var idArray = ids as long[] ?? [.. ids];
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
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.UserId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return [];
        }
        var rows = await fsql.Select<SysRole>()
            .Where(a => idArray.Contains(a.RoleId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.RoleId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysRole>()
            .Where(a => idArray.Contains(a.RoleId))
            .ToListAsync(a => new { a.RoleId, a.RoleName }, ct);
        return rows.ToDictionary(row => row.RoleId, row => row.RoleName);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetPostNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysPost>()
            .Where(a => idArray.Contains(a.PostId))
            .ToListAsync(a => new { a.PostId, a.PostName }, ct);
        return rows.ToDictionary(row => row.PostId, row => row.PostName);
    }

    public async Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return [];
        }
        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.DeptId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, string>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? [.. ids];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId))
            .ToListAsync(a => new { a.DeptId, a.DeptName }, ct);
        return rows.ToDictionary(row => row.DeptId, row => row.DeptName);
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        var idArray = roleIds as long[] ?? [.. roleIds];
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
        var idArray = deptIds as long[] ?? [.. deptIds];
        if (idArray.Length == 0)
        {
            return [];
        }

        var deptScope = idArray.ToList();
        if (includeChildren)
        {
            // 祖先链定位后代部门（与 FlowCategory 展开同一策略，避免 N 次递归查询）
            foreach (var deptId in idArray)
            {
                var token = deptId.ToString(CultureInfo.CurrentCulture);
                var ancestors = await fsql.Select<SysDept>()
                    .Where(a => a.Ancestors!.Contains(token))
                    .ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);
                deptScope.AddRange(ancestors
                    .Where(row => row.Ancestors is not null
                                  && row.Ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                      .Contains(token))
                    .Select(row => row.DeptId));
            }
        }

        var scope = deptScope.Distinct().ToArray();
        // 归属判定走 sys_user_dept（含兼职），主部门冗余列仅作展示与数据权限谓词
        var users = await fsql.Select<SysUserDept>()
            .Where(a => scope.Contains(a.DeptId))
            .ToListAsync(a => a.UserId, ct);
        return users.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, int>> CountEnabledUsersByDeptIdsAsync(
        IReadOnlyCollection<long> deptIds, CancellationToken ct = default)
    {
        var idArray = deptIds as long[] ?? [.. deptIds];
        if (idArray.Length == 0)
        {
            return new Dictionary<long, int>();
        }

        // 一次取全量部门祖先链 + 一次取各启用用户所属部门，避免逐部门递归查询（部门表规模有限）
        var depts = await fsql.Select<SysDept>().ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);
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
            var token = deptId.ToString(CultureInfo.CurrentCulture);
            var subtree = depts
                .Where(dept => dept.DeptId == deptId || IsDescendant(dept.Ancestors, token))
                .Select(dept => dept.DeptId)
                .ToHashSet();
            result[deptId] = subtree.Sum(id => countMap.GetValueOrDefault(id));
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<long, int>> CountUsersByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        var idArray = roleIds as long[] ?? [.. roleIds];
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

    /// <summary>祖先链（逗号分隔，含根到父）是否包含指定部门</summary>
    private static bool IsDescendant(string? ancestors, string token)
        => !string.IsNullOrEmpty(ancestors)
           && ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(token);

    public async Task<IReadOnlyList<long>> GetUserIdsByPostIdsAsync(IReadOnlyCollection<long> postIds,
        CancellationToken ct = default)
    {
        var idArray = postIds as long[] ?? [.. postIds];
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
            : await GetEnabledRoleIdsAsync(assigned, ct);
    }

    public async Task<long?> GetUserDeptIdAsync(long userId, CancellationToken ct = default)
        => await fsql.Select<SysUser>().Where(a => a.UserId == userId).FirstAsync(a => a.DeptId, ct);

    public async Task<long?> GetUserManagerIdAsync(long userId, CancellationToken ct = default)
        => await fsql.Select<SysUser>().Where(a => a.UserId == userId).FirstAsync(a => a.ManagerId, ct);

    public async Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct = default)
    {
        if (deptId <= 0)
        {
            return [];
        }

        var chain = new List<long>();
        var seen = new HashSet<long>();
        var cursor = deptId;
        // 既有脏环时按已访问集合截断，避免解析器死循环
        while (cursor > 0 && seen.Add(cursor))
        {
            var dept = await fsql.Select<SysDept>().Where(a => a.DeptId == cursor)
                .FirstAsync(a => new { a.DeptId, a.ParentId }, ct);
            if (dept is null)
            {
                break;
            }
            chain.Add(dept.DeptId);
            cursor = dept.ParentId;
        }
        return chain;
    }

    public async Task<IReadOnlyList<long>> GetDeptLeaderIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
    {
        var idArray = deptIds as long[] ?? [.. deptIds];
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId) && a.Leader != null)
            .ToListAsync(a => new { a.DeptId, a.Leader }, ct);
        var byDept = rows.Where(row => row.Leader is > 0)
            .ToDictionary(row => row.DeptId, row => row.Leader!.Value);
        // 保持调用方传入的层级顺序（level:dept 的 1..N 语义依赖顺序）
        return idArray.Where(byDept.ContainsKey).Select(id => byDept[id]).Distinct().ToArray();
    }

    public long? GetDeptLeaderId(long deptId)
        => fsql.Select<SysDept>()
            .Where(a => a.DeptId == deptId)
            .First(a => a.Leader);
}
