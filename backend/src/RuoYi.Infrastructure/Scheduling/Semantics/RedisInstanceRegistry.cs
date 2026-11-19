using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Scheduling.Semantics;

/// <summary>
/// Redis 心跳实例注册表（生产多实例，docs §5.7 静态分片）：
/// SADD 维护实例全集 + 每实例心跳键带 TTL；读取时剔除心跳过期的成员，避免已下线实例长期占用分片。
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

    /// <summary>全集集合 TTL（远大于心跳 TTL，避免集合本身过期丢失）</summary>
    private static readonly TimeSpan SetTtl = TimeSpan.FromDays(7);

    public async Task RegisterAsync(string instanceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        await cache.SetAsync(HeartbeatKeyPrefix + instanceId, timeProvider.GetUtcNow().ToUnixTimeSeconds(),
            Lease(ct), ct);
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

    private TimeSpan Lease(CancellationToken ct)
        => TimeSpan.FromSeconds(Math.Max(10, options.Value.InstanceLeaseSeconds));
}
