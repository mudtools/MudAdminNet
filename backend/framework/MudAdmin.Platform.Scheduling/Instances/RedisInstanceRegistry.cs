using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling.Instances;

/// <summary>
/// Redis 心跳实例注册表（生产多实例，docs/需求说明-01-系统基础设施.md 静态分片 / v2.0 §D3）：
/// SADD 维护实例全集 + 每实例心跳键（负载为角色与最后续约时刻）。
/// 在线判定按"心跳时刻距今是否超出租约"计算，心跳键本身保留更久（<see cref="PresenceTtl"/>），
/// 因此实例停止后仍能在运维页显示为"已失联"（角色与最后心跳可读），过期后才随集合成员一起清理。
/// 心跳续约由 <see cref="SchedulingInstanceHeartbeat"/> 周期执行。
/// </summary>
public sealed class RedisInstanceRegistry(
    ICacheStore cache,
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> options,
    TimeProvider timeProvider) : IInstanceRegistry
{
    /// <summary>实例全集集合键</summary>
    public const string InstancesKey = "scheduling:instances";

    /// <summary>单实例心跳键前缀</summary>
    public const string HeartbeatKeyPrefix = "scheduling:instance:";

    /// <summary>未知角色（历史数据缺少角色字段时）</summary>
    public const string UnknownRole = "unknown";

    /// <summary>
    /// 心跳键/全集成员保留期：必须远大于租约，否则"停止 90s → 已失联"的记录会随键过期立即消失，
    /// 运维页只能看到"少了一台"，无法判断是失联还是被摘除（v2.0 §D3/ 冒烟 5）。
    /// </summary>
    private static readonly TimeSpan PresenceTtl = TimeSpan.FromDays(7);

    public async Task RegisterAsync(string instanceId, string role, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        var heartbeat = new InstanceHeartbeat(string.IsNullOrWhiteSpace(role) ? UnknownRole : role.Trim(),
            timeProvider.GetUtcNow().ToUnixTimeSeconds());
        await cache.SetAsync(HeartbeatKeyPrefix + instanceId, heartbeat, PresenceTtl, ct);
        await cache.SetAddAsync(InstancesKey, instanceId, PresenceTtl, ct);
    }

    public async Task UnregisterAsync(string instanceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        // 正常停机：立即摘除，不再展示为"已失联"（区别于崩溃/断电留下的记录）
        await cache.RemoveAsync(HeartbeatKeyPrefix + instanceId, ct);
        await cache.SetRemoveAsync(InstancesKey, instanceId, ct);
    }

    public async Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default)
    {
        var snapshots = await ReadSnapshotsAsync(ct);
        // 稳定的排序保证各实例分片结果一致（分片算法依赖顺序）
        return snapshots
            .Where(snapshot => snapshot.Online)
            .Select(snapshot => snapshot.Info.InstanceId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 实例明细：保留已失联成员（心跳超出租约）供运维页展示；
    /// 只有"集合里有成员但心跳键已彻底消失"的僵尸记录才在读取时惰性剔除（无角色/无时间可展示）。
    /// </summary>
    public async Task<IReadOnlyList<InstanceHeartbeatInfo>> GetInstancesAsync(CancellationToken ct = default)
    {
        var snapshots = await ReadSnapshotsAsync(ct);
        return snapshots
            .Select(snapshot => snapshot.Info)
            .OrderBy(info => info.InstanceId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>读取全部成员并投影为明细（含在线标记）；顺手剔除无心跳记录的僵尸成员</summary>
    private async Task<List<InstanceSnapshot>> ReadSnapshotsAsync(CancellationToken ct)
    {
        var members = await cache.SetMembersAsync(InstancesKey, ct);
        if (members.Count == 0)
        {
            return [];
        }

        var keys = members.Select(member => HeartbeatKeyPrefix + member).ToList();
        var heartbeats = await cache.GetManyAsync<InstanceHeartbeat>(keys, ct);
        var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        var leaseSeconds = Lease().TotalSeconds;

        var snapshots = new List<InstanceSnapshot>(members.Count);
        foreach (var member in members)
        {
            if (!heartbeats.TryGetValue(HeartbeatKeyPrefix + member, out var heartbeat) || heartbeat is null)
            {
                // 心跳键已过期（超过 PresenceTtl）：无角色/无时间可展示，从全集剔除避免无限膨胀
                await cache.SetRemoveAsync(InstancesKey, member, ct);
                continue;
            }

            var lastHeartbeatAt = DateTimeOffset.FromUnixTimeSeconds(heartbeat.At);
            var online = now - heartbeat.At <= leaseSeconds;
            snapshots.Add(new InstanceSnapshot(
                new InstanceHeartbeatInfo(member,
                    string.IsNullOrWhiteSpace(heartbeat.Role) ? UnknownRole : heartbeat.Role,
                    lastHeartbeatAt, online),
                online));
        }

        return snapshots;
    }

    private TimeSpan Lease()
        => TimeSpan.FromSeconds(Math.Max(10, options.Value.InstanceLeaseSeconds));

    /// <summary>成员心跳投影（明细 + 是否在线），在线判定与展示口径同源</summary>
    private sealed record InstanceSnapshot(InstanceHeartbeatInfo Info, bool Online);

    /// <summary>心跳键负载（角色 + 最后续约秒级时间戳）</summary>
    public sealed record InstanceHeartbeat(string Role, long At);
}
