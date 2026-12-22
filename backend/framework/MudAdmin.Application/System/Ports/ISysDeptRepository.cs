using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 部门仓储端口。
/// 约定：<see cref="GetAsync"/> 与 <see cref="GetByIdsAsync"/> 为**无数据权限**的聚合加载
/// （源 deptMapper.selectById 未挂 @DataPermission）；数据范围校验走 <see cref="IsVisibleAsync"/>，
/// 由用例在详情/修改/删除前显式调用。
/// </summary>
public interface ISysDeptRepository
{
    /// <summary>按主键加载（不叠加数据权限）</summary>
    Task<SysDept?> GetAsync(long deptId, CancellationToken ct = default);

    /// <summary>按主键批量加载（不叠加数据权限）</summary>
    Task<IReadOnlyList<SysDept>> GetByIdsAsync(IReadOnlyCollection<long> deptIds, CancellationToken ct = default);

    /// <summary>全量加载（不叠加数据权限；批量导入解析与数据范围判定的基础数据）</summary>
    Task<IReadOnlyList<SysDept>> ListAsync(CancellationToken ct = default);

    /// <summary>按祖先链批量加载后代部门（祖先列表包含 deptId 的所有层级）</summary>
    Task<IReadOnlyList<SysDept>> GetDescendantsAsync(long deptId, CancellationToken ct = default);

    /// <summary>同父部门下名称是否已存在（源 checkDeptNameUnique：deptName + parentId）</summary>
    Task<bool> ExistsByNameAsync(string deptName, long parentId, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 物理删除同父级同名墓碑行（del_flag='1'，W5/B6 唯一索引 uk_sys_dept_parent_name_del_flag 的插入前清理）
    /// </summary>
    Task<int> PurgeDeletedAsync(long parentId, string deptName, CancellationToken ct = default);

    /// <summary>目标部门在当前用户数据范围内是否可见</summary>
    Task<bool> IsVisibleAsync(long deptId, CancellationToken ct = default);

    /// <summary>
    /// 目标部门是否可用：数据范围可见且未停用。
    /// 用于「归属 / 上级」类写场景，一次查询同时判定可见性与状态。
    /// </summary>
    Task<bool> IsUsableAsync(long deptId, CancellationToken ct = default);

    /// <summary>新增部门</summary>
    Task AddAsync(SysDept entity, CancellationToken ct = default);

    /// <summary>修改部门（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(SysDept entity, CancellationToken ct = default);

    /// <summary>逻辑删除部门</summary>
    Task<int> DeleteAsync(long deptId, CancellationToken ct = default);
}
