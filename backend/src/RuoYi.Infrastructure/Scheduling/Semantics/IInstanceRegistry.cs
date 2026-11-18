namespace RuoYi.Infrastructure.Scheduling.Semantics;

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

/// <summary>
/// 单实例注册表（开发/单机）：固定返回自身；生产替换为 Redis 心跳实现。
/// </summary>
public sealed class SingleInstanceRegistry(string instanceId) : IInstanceRegistry
{
    public Task RegisterAsync(string instanceId, CancellationToken ct = default) => Task.CompletedTask;

    public Task UnregisterAsync(string instanceId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([instanceId]);
}

/// <summary>
/// 静态分片计算器（对应源端 testStaticShardingJob：按实例数把 [fromId,toId] 均匀切分）。
/// 纯函数，单测直接覆盖；分片规则：id 落在 [(i*step), ((i+1)*step)) 区间的实例处理。
/// </summary>
public static class StaticSharding
{
    /// <summary>按实例总数把 [from,to] 区间切分成 index 实例的子区间（含端点）</summary>
    public static (long From, long To) ShardRange(long from, long to, int instanceIndex, int instanceCount)
    {
        if (instanceCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(instanceCount), "实例数必须大于 0");
        }

        var total = to - from + 1;
        var baseSize = total / instanceCount;
        var remainder = (int)(total % instanceCount);
        var begin = from + (long)instanceIndex * baseSize + Math.Min(instanceIndex, remainder);
        var size = baseSize + (instanceIndex < remainder ? 1 : 0);
        return size <= 0 ? (from, from - 1) : (begin, begin + size - 1);
    }
}