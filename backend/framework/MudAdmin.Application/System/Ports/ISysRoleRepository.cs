using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 角色仓储端口（对应源 SysRoleMapper + 角色授权关联表维护）。
/// 数据权限列与源注解一致：create_dept + create_by；<see cref="CountVisibleAsync"/> 用于
/// "无权限访问部分角色数据" 判定（源 selectRoleCount）。
/// sys_role_menu / sys_role_dept 视为角色聚合的授权组成部分，随聚合一并维护（不跨聚合编排）。
/// </summary>
public interface ISysRoleRepository
{
    /// <summary>按主键加载（叠加数据权限）</summary>
    Task<SysRole?> GetAsync(long roleId, CancellationToken ct = default);

    /// <summary>按主键批量加载（不叠加数据权限；调用前须做数据范围校验）</summary>
    Task<IReadOnlyList<SysRole>> GetByIdsAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>角色名称是否已存在</summary>
    Task<bool> ExistsByNameAsync(string roleName, long? excludeId = null, CancellationToken ct = default);

    /// <summary>角色权限字符是否已存在</summary>
    Task<bool> ExistsByKeyAsync(string roleKey, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 物理删除同权限字符墓碑行（del_flag='1'，W5/B6 唯一索引 uk_sys_role_role_key_del_flag 的插入前清理）
    /// </summary>
    Task<int> PurgeDeletedAsync(string roleKey, CancellationToken ct = default);

    /// <summary>给定角色中当前用户可见的数量（源 checkRoleDataScope：count != size 即越权）</summary>
    Task<long> CountVisibleAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>新增角色</summary>
    Task AddAsync(SysRole entity, CancellationToken ct = default);

    /// <summary>修改角色（0 行受影响表示目标行不可见或已删除）</summary>
    Task<bool> UpdateAsync(SysRole entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除角色</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>读取角色已授权菜单ID</summary>
    Task<IReadOnlyList<long>> GetMenuIdsAsync(long roleId, CancellationToken ct = default);

    /// <summary>
    /// 按域重建角色菜单授权：只清理该角色在 <paramref name="domain"/> 域内的关联后插入本次集合，
    /// 另一域既有授权保持不变（域真相源为 sys_menu.domain）。
    /// </summary>
    Task ReplaceMenusAsync(long roleId, string domain, IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default);

    /// <summary>读取角色自定义数据权限部门ID</summary>
    Task<IReadOnlyList<long>> GetDeptIdsAsync(long roleId, CancellationToken ct = default);

    /// <summary>重建角色自定义数据权限部门（先清后插，源 insertRoleDept 语义）</summary>
    Task ReplaceDeptScopesAsync(long roleId, IReadOnlyCollection<long> deptIds, CancellationToken ct = default);

    /// <summary>删除指定部门的自定义数据权限引用（删除部门前清理 sys_role_dept 孤儿行）</summary>
    Task<int> RemoveDeptScopesByDeptAsync(long deptId, CancellationToken ct = default);

    /// <summary>删除角色关联（菜单/部门授权），删除角色前调用</summary>
    Task DeleteLinksAsync(IReadOnlyCollection<long> roleIds, CancellationToken ct = default);
}
