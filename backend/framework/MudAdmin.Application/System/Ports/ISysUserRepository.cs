using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 用户仓储端口。数据权限列与源注解一致：dept_id + create_by。
/// sys_user_role / sys_user_post 视为用户聚合的关联组成部分（随聚合维护）。
/// 数据范围校验走 <see cref="IsVisibleAsync"/>。
/// </summary>
public interface ISysUserRepository
{
    /// <summary>按主键加载（不叠加数据权限）</summary>
    Task<SysUser?> GetAsync(long userId, CancellationToken ct = default);

    /// <summary>按主键批量加载（不叠加数据权限）</summary>
    Task<IReadOnlyList<SysUser>> GetByIdsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>按登录账号加载（源 selectUserByUserName；导入时用于判定新增/更新）</summary>
    Task<SysUser?> GetByUserNameAsync(string userName, CancellationToken ct = default);

    /// <summary>目标用户在当前用户数据范围内是否可见</summary>
    Task<bool> IsVisibleAsync(long userId, CancellationToken ct = default);

    /// <summary>目标用户集合在当前用户数据范围内的可见数量（authUser 系列批量校验）</summary>
    Task<long> CountVisibleAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>读取用户直属上级 id（汇报线闭环校验用；不叠加数据权限）</summary>
    Task<long?> GetManagerIdAsync(long userId, CancellationToken ct = default);

    /// <summary>登录账号是否已存在</summary>
    Task<bool> ExistsByUserNameAsync(string userName, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 物理删除同名墓碑行（del_flag='1'，W5/B6 唯一索引 uk_sys_user_user_name_del_flag 的插入前清理；
    /// 墓碑行本为已删数据，操作日志另有留存）
    /// </summary>
    Task<int> PurgeDeletedAsync(string userName, CancellationToken ct = default);

    /// <summary>手机号是否已存在</summary>
    Task<bool> ExistsByPhoneAsync(string phoneNumber, long? excludeId = null, CancellationToken ct = default);

    /// <summary>邮箱是否已存在</summary>
    Task<bool> ExistsByEmailAsync(string email, long? excludeId = null, CancellationToken ct = default);

    /// <summary>工号是否已存在（同步认领键；应用层唯一）</summary>
    Task<bool> ExistsByEmployeeNoAsync(string employeeNo, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 重建用户部门集合（唯一写入点）：同事务内“先删后插”关联表并回写主部门冗余列。
    /// 守不变量：主部门必须在集合内；每个部门必须存在且未删除。
    /// </summary>
    Task ReplaceDeptsAsync(long userId, IReadOnlyCollection<long> deptIds, long? primaryDeptId,
        CancellationToken ct = default);

    /// <summary>读取用户部门集合（主部门置首，其余按部门 id 升序）</summary>
    Task<IReadOnlyList<long>> GetDeptIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>读取主部门 id（无则 null）</summary>
    Task<long?> GetPrimaryDeptIdAsync(long userId, CancellationToken ct = default);

    /// <summary>读取归属指定部门的用户 id；includeChildren=true 时含子树（应用层展开，不下推子查询）</summary>
    Task<IReadOnlyList<long>> GetUserIdsByDeptIdAsync(long deptId, bool includeChildren, CancellationToken ct = default);

    /// <summary>新增用户</summary>
    Task AddAsync(SysUser entity, CancellationToken ct = default);

    /// <summary>修改用户（0 行受影响表示目标行不可见或已删除）</summary>
    Task<bool> UpdateAsync(SysUser entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除用户</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>读取用户角色ID</summary>
    Task<IReadOnlyList<long>> GetRoleIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>读取用户岗位ID</summary>
    Task<IReadOnlyList<long>> GetPostIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>重建用户角色关联（先清后插，源 insertUserRole(clear=true)）</summary>
    Task ReplaceRolesAsync(long userId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>重建用户岗位关联（先清后插，源 insertUserPost(clear=true)）</summary>
    Task ReplacePostsAsync(long userId, IReadOnlyCollection<long> postIds, CancellationToken ct = default);

    /// <summary>批量新增用户-角色关联（授予角色，源 insertUserAuth）</summary>
    Task AddRolesAsync(long userId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>删除指定用户的角色关联（可限定角色；为空表示全部）</summary>
    Task<int> RemoveRolesAsync(IReadOnlyCollection<long> userIds, IReadOnlyCollection<long>? roleIds,
        CancellationToken ct = default);

    /// <summary>删除用户关联（角色/岗位），删除用户前调用</summary>
    Task DeleteLinksAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>按登录账号批量加载（同步认领/查重，缺失项不出现）</summary>
    Task<IReadOnlyList<SysUserNameRow>> ListByUserNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default);

    /// <summary>按昵称批量加载（同步认领键，缺失项不出现）</summary>
    Task<IReadOnlyList<SysUserNameRow>> ListByNickNamesAsync(IEnumerable<string> nickNames,
        CancellationToken ct = default);

    /// <summary>按工号批量加载（跨源同人归并键，缺失项不出现）</summary>
    Task<IReadOnlyList<SysUserNameRow>> ListByEmployeeNosAsync(IEnumerable<string> employeeNos,
        CancellationToken ct = default);
}
