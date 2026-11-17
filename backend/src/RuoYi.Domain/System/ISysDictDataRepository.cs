namespace RuoYi.Domain.System;

/// <summary>
/// 字典数据仓储端口（对应源 SysDictDataMapper + 字典类型服务对 sys_dict_data 的联动查询）。
/// 按聚合切分：加载聚合 → 行为变更 → 保存；跨聚合联动（字典类型删除前的已分配校验、
/// 字典类型改名时的子表级联）暴露为此端口的按类型能力。
/// sys_dict_data 为物理删除（无 del_flag），且无 Version 列（不做乐观锁 CAS）。
/// </summary>
public interface ISysDictDataRepository
{
    /// <summary>按主键加载</summary>
    Task<SysDictData?> GetAsync(long dictCode, CancellationToken ct = default);

    /// <summary>按主键集合批量加载（对应源 selectByIds）</summary>
    Task<IReadOnlyList<SysDictData>> GetByIdsAsync(IReadOnlyCollection<long> dictCodes, CancellationToken ct = default);

    /// <summary>
    /// 加载某字典类型下的全部聚合（dict_sort 升序），供写用例使用（字典类型改名级联）。
    /// 注意：缓存回填/展示类读取走 <c>ISysDictDataReader</c>（返回 VO），不要用本方法兼职读模型。
    /// </summary>
    Task<IReadOnlyList<SysDictData>> LoadByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>按字典类型是否存在数据（对应源 deleteDictTypeByIds 的"已分配"校验）</summary>
    Task<bool> ExistsByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>键值唯一性校验（dictType+dictValue，排除 excludeCode；对应源 checkDictDataUnique）</summary>
    Task<bool> ExistsByValueAsync(string dictType, string dictValue, long? excludeCode = null, CancellationToken ct = default);

    /// <summary>新增（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync(SysDictData entity, CancellationToken ct = default);

    /// <summary>按主键更新（返回 false 表示目标不存在）</summary>
    Task<bool> UpdateAsync(SysDictData entity, CancellationToken ct = default);

    /// <summary>批量删除（物理删除），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> dictCodes, CancellationToken ct = default);
}