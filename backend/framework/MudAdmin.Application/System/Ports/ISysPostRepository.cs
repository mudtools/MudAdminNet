using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 岗位仓储端口（对应源 SysPostMapper；聚合语义：加载/保存/唯一性判定/批量删除）。
/// 签名不含任何 ORM 类型；数据权限（dept_id + create_by）由实现内部叠加，
/// 不可见行等价于不存在（防 IDOR）。
/// </summary>
public interface ISysPostRepository
{
    /// <summary>按主键加载（叠加数据权限）</summary>
    Task<SysPost?> GetAsync(long postId, CancellationToken ct = default);

    /// <summary>按主键批量加载（叠加数据权限）</summary>
    Task<IReadOnlyList<SysPost>> GetByIdsAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default);

    /// <summary>岗位编码是否已存在（excludeId 用于修改场景排除自身）</summary>
    Task<bool> ExistsByCodeAsync(string postCode, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 物理删除同编码墓碑行（del_flag='1'，W5/B6 唯一索引 uk_sys_post_post_code_del_flag 的插入前清理）
    /// </summary>
    Task<int> PurgeDeletedAsync(string postCode, CancellationToken ct = default);

    /// <summary>同部门下岗位名称是否已存在（源 checkPostNameUnique：postName + deptId）</summary>
    Task<bool> ExistsByNameAsync(string postName, long deptId, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增岗位</summary>
    Task AddAsync(SysPost entity, CancellationToken ct = default);

    /// <summary>修改岗位（0 行受影响表示目标行不可见或已删除）</summary>
    Task<bool> UpdateAsync(SysPost entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default);
}
