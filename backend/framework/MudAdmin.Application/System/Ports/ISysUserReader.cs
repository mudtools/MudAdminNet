namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 用户读侧端口：其他模块（部门/岗位/角色）写用例需要的用户关联计数。
/// 用户模块迁移后在此继续扩展（按用户查角色/岗位、按条件检索等）。
/// 由 Infrastructure.ReadModels 实现。
/// </summary>
public interface ISysUserReader
{
    /// <summary>部门下是否存在用户（源 checkDeptExistUser）</summary>
    Task<bool> ExistsInDeptAsync(long deptId, CancellationToken ct = default);

    /// <summary>岗位已分配用户数（源 countUserPostById：sys_user_post 计数）</summary>
    Task<long> CountByPostAsync(long postId, CancellationToken ct = default);

    /// <summary>角色已分配用户数（源 countUserRoleByRoleId：sys_user_role 计数）</summary>
    Task<long> CountByRoleAsync(long roleId, CancellationToken ct = default);

    /// <summary>角色下已分配用户ID（源 selectUserIdsByRoleId）</summary>
    Task<IReadOnlyList<long>> GetUserIdsByRoleAsync(long roleId, CancellationToken ct = default);
}
