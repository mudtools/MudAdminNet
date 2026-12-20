using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 菜单仓储端口（写入与聚合加载）。
/// sys_role_menu 关联的清理由用例显式调用（菜单删除时级联清理）。
/// </summary>
public interface ISysMenuRepository
{
    /// <summary>按主键加载</summary>
    Task<SysMenu?> GetAsync(long menuId, CancellationToken ct = default);

    /// <summary>按主键批量加载</summary>
    Task<IReadOnlyList<SysMenu>> GetByIdsAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default);

    /// <summary>按业务应用加载已归属菜单（解除归属与发布校验使用）</summary>
    Task<IReadOnlyList<SysMenu>> GetByBusinessAppAsync(long businessAppId, CancellationToken ct = default);

    /// <summary>按父菜单加载直属子节点（边界变更时同步按钮）</summary>
    Task<IReadOnlyList<SysMenu>> GetByParentIdAsync(long parentId, CancellationToken ct = default);

    /// <summary>同父级下菜单名称是否已存在（源 checkMenuNameUnique）</summary>
    Task<bool> ExistsByNameAsync(string menuName, long parentId, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>新增菜单</summary>
    Task AddAsync(SysMenu entity, CancellationToken ct = default);

    /// <summary>修改菜单（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(SysMenu entity, CancellationToken ct = default);

    /// <summary>批量物理删除菜单（sys_menu 无 del_flag）</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default);

    /// <summary>清理菜单的角色授权关联（源 roleMenuMapper.deleteByMenuIds）</summary>
    Task<int> DeleteRoleLinksAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default);

    /// <summary>列出全部启用菜单的非空权限标识（去重；技能元数据依赖校验用）</summary>
    Task<IReadOnlySet<string>> ListPermissionsAsync(CancellationToken ct = default);
}
