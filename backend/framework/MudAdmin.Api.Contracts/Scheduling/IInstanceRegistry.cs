namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 实例注册表端口（静态分片/广播的实例发现依据，对应源端 SnailJob 客户端注册表）。
/// 生产实现基于 Redis 心跳（实例启动注册、停止注销、过期清理）；开发场景可注册单实例实现。
/// </summary>
public interface IInstanceRegistry
{
    /// <summary>注册/续约当前实例（role 标识宿主角色：api / worker）</summary>
    Task RegisterAsync(string instanceId, string role, CancellationToken ct = default);

    /// <summary>注销当前实例</summary>
    Task UnregisterAsync(string instanceId, CancellationToken ct = default);

    /// <summary>获取当前存活实例列表（分片计算的对端集合）</summary>
    Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default);

    /// <summary>
    /// 实例明细（含已失联成员）：运维页需要"角色 + 最后心跳 + 在线标记"，
    /// 只返回 ID 的 <see cref="GetActiveInstancesAsync"/> 无法支撑。
    /// </summary>
    Task<IReadOnlyList<InstanceHeartbeatInfo>> GetInstancesAsync(CancellationToken ct = default);
}

/// <summary>实例心跳明细（<paramref name="Online"/>=false 表示仍在集合中但心跳键已过期）</summary>
public sealed record InstanceHeartbeatInfo(
    string InstanceId,
    string Role,
    DateTimeOffset? LastHeartbeatAt,
    bool Online);
