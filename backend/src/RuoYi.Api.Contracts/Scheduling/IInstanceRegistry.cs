using RuoYi.Api.Contracts.Scheduling;
namespace RuoYi.Api.Contracts.Scheduling;

/// <summary>
/// 实例注册表端口（静态分片/广播的实例发现依据，对应源端 SnailJob 客户端注册表）。
/// 生产实现基于 Redis 心跳（实例启动注册、停止注销、过期清理）；开发场景可注册单实例实现。
/// </summary>
public interface IInstanceRegistry
{
    /// <summary>注册当前实例并启动心跳保活</summary>
    Task RegisterAsync(string instanceId, CancellationToken ct = default);

    /// <summary>注销当前实例</summary>
    Task UnregisterAsync(string instanceId, CancellationToken ct = default);

    /// <summary>获取当前存活实例列表（分片计算的对端集合）</summary>
    Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default);
}