using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 字典类型仓储端口（对应源 SysDictTypeMapper）。
/// 按聚合切分：加载聚合 → 行为变更 → 保存；跨表联动（子表已分配校验、子表 dict_type 级联改名）
/// 收敛在 <see cref="ISysDictDataRepository"/> 与用例层，本端口只负责 sys_dict_type 单表。
/// sys_dict_type 为物理删除（无 del_flag），且无 Version 列（不做乐观锁 CAS）。
/// </summary>
public interface ISysDictTypeRepository
{
    /// <summary>按主键加载</summary>
    Task<SysDictType?> GetAsync(long dictId, CancellationToken ct = default);

    /// <summary>按主键集合批量加载（对应源 selectByIds）</summary>
    Task<IReadOnlyList<SysDictType>> GetByIdsAsync(IReadOnlyCollection<long> dictIds, CancellationToken ct = default);

    /// <summary>字典类型唯一性校验（排除 excludeId；对应源 checkDictTypeUnique）</summary>
    Task<bool> ExistsByTypeAsync(string dictType, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync(SysDictType entity, CancellationToken ct = default);

    /// <summary>按主键更新（返回 false 表示目标不存在；type 变化时由调用方处理旧缓存失效与子表级联）</summary>
    Task<bool> UpdateAsync(SysDictType entity, CancellationToken ct = default);

    /// <summary>批量删除（物理删除），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> dictIds, CancellationToken ct = default);
}
