using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录只读门面：实现 <see cref="ISystemDirectory"/>，按实体类型委派给四个协作者，
/// 自身只做路由，不承载查询实现（新增方法不得在此夹带 SQL）。
/// </summary>
public sealed class SystemDirectory(
    UserDirectory users,
    RoleDirectory roles,
    PostDirectory posts,
    DeptDirectory depts) : ISystemDirectory
{
    public Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default)
        => depts.GetDeptsAsync(ct);

    public Task<IReadOnlyList<DirectoryDept>> GetScopedDeptsAsync(string? permissionKey = null,
        CancellationToken ct = default)
        => depts.GetScopedDeptsAsync(permissionKey, ct);

    public Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
        => users.ListUsersAsync(code, name, deptId, pageNum, pageSize, ct);

    public Task<DirectoryPage> ListUsersInScopeAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, string? permissionKey = null, CancellationToken ct = default)
        => users.ListUsersInScopeAsync(code, name, deptId, pageNum, pageSize, permissionKey, ct);

    public Task<DirectoryUserOptionPage> ListWorkflowUserOptionsAsync(string? code, string? name,
        long? deptId, int pageNum, int pageSize, CancellationToken ct = default)
        => users.ListWorkflowUserOptionsAsync(code, name, deptId, pageNum, pageSize, ct);

    public Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
        CancellationToken ct = default)
        => roles.ListRolesAsync(code, name, pageNum, pageSize, ct);

    public Task<DirectoryPage> ListEnabledRolesAsync(string? keyword, int pageNum, int pageSize,
        CancellationToken ct = default)
        => roles.ListEnabledRolesAsync(keyword, pageNum, pageSize, ct);

    public Task<DirectoryPage> ListPostsAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, CancellationToken ct = default)
        => posts.ListPostsAsync(code, name, deptId, pageNum, pageSize, ct);

    public Task<IReadOnlyDictionary<long, string>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => users.GetUserNamesAsync(ids, ct);

    public Task<IReadOnlyDictionary<long, string>> GetUserCodesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => users.GetUserCodesAsync(ids, ct);

    public Task<IReadOnlyDictionary<long, long>> GetUserDeptIdMapAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => users.GetUserDeptIdMapAsync(ids, ct);

    public Task<IReadOnlyList<long>> GetEnabledUserIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => users.GetEnabledUserIdsAsync(ids, ct);

    public Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => roles.GetEnabledRoleIdsAsync(ids, ct);

    public Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => roles.GetRoleNamesAsync(ids, ct);

    public Task<IReadOnlyDictionary<long, string>> GetPostNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => posts.GetPostNamesAsync(ids, ct);

    public Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => depts.GetEnabledDeptIdsAsync(ids, ct);

    public Task<IReadOnlyDictionary<long, string>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
        => depts.GetDeptNamesAsync(ids, ct);

    public Task<IReadOnlyList<long>> GetUserIdsByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
        => users.GetUserIdsByRoleIdsAsync(roleIds, ct);

    public Task<IReadOnlyList<long>> GetUserIdsByDeptIdsAsync(IReadOnlyCollection<long> deptIds,
        bool includeChildren, CancellationToken ct = default)
        => users.GetUserIdsByDeptIdsAsync(deptIds, includeChildren, ct);

    public Task<IReadOnlyList<long>> GetUserIdsByPostIdsAsync(IReadOnlyCollection<long> postIds,
        CancellationToken ct = default)
        => users.GetUserIdsByPostIdsAsync(postIds, ct);

    public Task<IReadOnlyList<long>> GetUserRoleIdsAsync(long userId, CancellationToken ct = default)
        => users.GetUserRoleIdsAsync(userId, ct);

    public Task<long?> GetUserDeptIdAsync(long userId, CancellationToken ct = default)
        => users.GetUserDeptIdAsync(userId, ct);

    public Task<long?> GetUserManagerIdAsync(long userId, CancellationToken ct = default)
        => users.GetUserManagerIdAsync(userId, ct);

    public Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct = default)
        => depts.GetDeptChainAsync(deptId, ct);

    public Task<IReadOnlyList<long>> GetDeptLeaderIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
        => depts.GetDeptLeaderIdsAsync(deptIds, ct);

    public long? GetDeptLeaderId(long deptId)
        => depts.GetDeptLeaderId(deptId);

    public Task<IReadOnlyDictionary<long, int>> CountEnabledUsersByDeptIdsAsync(
        IReadOnlyCollection<long> deptIds, CancellationToken ct = default)
        => users.CountEnabledUsersByDeptIdsAsync(deptIds, ct);

    public Task<IReadOnlyDictionary<long, int>> CountUsersByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
        => users.CountUsersByRoleIdsAsync(roleIds, ct);
}
