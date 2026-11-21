using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Scheduling.Semantics;

/// <summary>
/// Redis 心跳实例注册表（生产多实例，docs §5.7 静态分片 / v2.0 §D3）：
/// SADD 维护实例全集 + 每实例心跳键带 TTL（值为角色与最后续约时刻）；读取时剔除心跳过期的成员，
/// 但运维页需要看到"已失联"成员，故另提供 <see cref="GetInstancesAsync"/> 返回全集明细。
/// 心跳续约由 <see cref="SchedulingInstanceHeartbeat"/> 周期执行。
/// </summary>
public sealed class RedisInstanceRegistry(
    ICacheStore cache,
    IOptions<SchedulingOptions> options,
    TimeProvider timeProvider) : IInstanceRegistry
{
    /// <summary>实例全集集合键</summary>
    public const string InstancesKey = "scheduling:instances";

    /// <summary>单实例心跳键前缀</summary>
    public const string HeartbeatKeyPrefix = "scheduling:instance:";

    /// <summary>未知角色（心跳已过期，角色信息随键一起丢失）</summary>
    public const string UnknownRole = "unknown";

    /// <summary>全集集合 TTL（远大于心跳 TTL，避免集合本身过期丢失）</summary>
    private static readonly TimeSpan SetTtl = TimeSpan.FromDays(7);

    public async Task RegisterAsync(string instanceId, string role, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        var heartbeat = new InstanceHeartbeat(string.IsNullOrWhiteSpace(role) ? UnknownRole : role.Trim(),
            timeProvider.GetUtcNow().ToUnixTimeSeconds());
        await cache.SetAsync(HeartbeatKeyPrefix + instanceId, heartbeat, Lease(ct), ct);
        await cache.SetAddAsync(InstancesKey, instanceId, SetTtl, ct);
    }

    public async Task UnregisterAsync(string instanceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        await cache.RemoveAsync(HeartbeatKeyPrefix + instanceId, ct);
        await cache.SetRemoveAsync(InstancesKey, instanceId, ct);
    }

    public async Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default)
    {
        var members = await cache.SetMembersAsync(InstancesKey, ct);
        var active = new List<string>(members.Count);
        foreach (var member in members)
        {
            if (await cache.ExistsAsync(HeartbeatKeyPrefix + member, ct))
            {
                active.Add(member);
            }
            else
            {
                // 心跳过期的成员惰性清理（避免集合无限膨胀）
                await cache.SetRemoveAsync(InstancesKey, member, ct);
            }
        }

        // 稳定的排序保证各实例分片结果一致（分片算法依赖顺序）
        return active.OrderBy(id => id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 实例明细：保留已失联成员（心跳键过期）供运维页展示，不在此路径做惰性清理，
    /// 避免"概览/实例"页刷新把失联记录抹掉后无法排障。
    /// </summary>
    public async Task<IReadOnlyList<InstanceHeartbeatInfo>> GetInstancesAsync(CancellationToken ct = default)
    {
        var members = await cache.SetMembersAsync(InstancesKey, ct);
        if (members.Count == 0)
        {
            return [];
        }

        var keys = members.Select(member => HeartbeatKeyPrefix + member).ToList();
        var heartbeats = await cache.GetManyAsync<InstanceHeartbeat>(keys, ct);

        var items = new List<InstanceHeartbeatInfo>(members.Count);
        foreach (var member in members.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (heartbeats.TryGetValue(HeartbeatKeyPrefix + member, out var heartbeat) && heartbeat is not null)
            {
                items.Add(new InstanceHeartbeatInfo(member, heartbeat.Role,
                    DateTimeOffset.FromUnixTimeSeconds(heartbeat.At), Online: true));
            }
            else
            {
                items.Add(new InstanceHeartbeatInfo(member, UnknownRole, null, Online: false));
            }
        }

        return items;
    }

    private TimeSpan Lease(CancellationToken ct)
        => TimeSpan.FromSeconds(Math.Max(10, options.Value.InstanceLeaseSeconds));

    /// <summary>心跳键负载（角色 + 最后续约秒级时间戳）；键过期即视为失联</summary>
    public sealed record InstanceHeartbeat(string Role, long At);
}
