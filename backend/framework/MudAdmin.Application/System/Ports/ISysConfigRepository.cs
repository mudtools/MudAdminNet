using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 参数配置仓储端口（对应源 SysConfigMapper）。
/// 按聚合切分：加载聚合 → 行为变更 → 保存；不暴露 ORM 类型；实现见 Infrastructure.Persistence.Repositories.SysConfigRepository。
/// sys_config 为物理删除（无 del_flag），且无 Version 列（不做乐观锁 CAS）。
/// </summary>
public interface ISysConfigRepository
{
    /// <summary>按主键加载</summary>
    Task<SysConfig?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按键名加载（缓存未命中时回源查询）</summary>
    Task<SysConfig?> GetByKeyAsync(string configKey, CancellationToken ct = default);

    /// <summary>键名唯一性校验（排除 excludeId；对应源 checkConfigKeyUnique）</summary>
    Task<bool> ExistsByKeyAsync(string configKey, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync(SysConfig entity, CancellationToken ct = default);

    /// <summary>按主键更新（返回 false 表示目标不存在；key 变化时由调用方处理旧缓存失效）</summary>
    Task<bool> UpdateAsync(SysConfig entity, CancellationToken ct = default);

    /// <summary>批量删除（物理删除），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
