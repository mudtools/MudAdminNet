using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Health;

/// <summary>
/// Redis 实例注册表测试（docs/需求说明-01-系统基础设施.md 静态分片 / v2.0 §D3）：心跳注册/续约、超出租约不参与分片
/// 但保留"已失联"明细、无心跳僵尸成员惰性剔除、注销、排序稳定。
/// </summary>
public class InstanceRegistryTests
{
    private sealed class FakeCacheStore : ICacheStore
    {
        public Dictionary<string, object?> Values { get; } = [];

        public Dictionary<string, HashSet<string>> Sets { get; } = [];

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(Values.TryGetValue(key, out var value) ? (T?)value : default);

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (Values.TryGetValue(key, out var value) && value is T typed)
                {
                    result[key] = typed;
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, T>>(result);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            foreach (var (key, value) in values)
            {
                Values[key] = value;
            }
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            if (Values.ContainsKey(key))
            {
                return Task.FromResult(false);
            }
            Values[key] = value;
            return Task.FromResult(true);
        }

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.Remove(key));

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.ContainsKey(key));

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(1L);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
        {
            if (!Values.TryGetValue(key, out var value))
            {
                return Task.FromResult<T?>(default);
            }
            Values.Remove(key);
            return Task.FromResult((T?)value);
        }

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            if (!Sets.TryGetValue(key, out var set))
            {
                set = [];
                Sets[key] = set;
            }
            set.Add(member);
            return Task.CompletedTask;
        }

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
        {
            if (Sets.TryGetValue(key, out var set))
            {
                set.Remove(member);
            }
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(
                Sets.TryGetValue(key, out var set) ? set.ToList() : []);
    }

    private static RedisInstanceRegistry Registry(FakeCacheStore cache, TimeProvider? timeProvider = null)
        => new(cache, Options.Create(new SchedulingOptions
        {
            InstanceId = "node-1",
            InstanceLeaseSeconds = 90,
        }), timeProvider ?? TimeProvider.System);

    [Fact]
    public async Task 注册应写心跳与实例集合()
    {
        var cache = new FakeCacheStore();
        await Registry(cache).RegisterAsync("node-1", "worker");

        Assert.True(cache.Values.ContainsKey(RedisInstanceRegistry.HeartbeatKeyPrefix + "node-1"));
        Assert.Contains("node-1", cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }

    [Fact]
    public async Task 心跳超出租约的实例不应参与分片但保留失联明细()
    {
        var cache = new FakeCacheStore();
        var now = DateTimeOffset.UtcNow;
        var registry = Registry(cache, new FixedTimeProvider(now));
        await cache.SetAsync(RedisInstanceRegistry.HeartbeatKeyPrefix + "node-dead",
            new RedisInstanceRegistry.InstanceHeartbeat("worker", now.AddMinutes(-10).ToUnixTimeSeconds()));
        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-dead");

        var active = await registry.GetActiveInstancesAsync();
        var instances = await registry.GetInstancesAsync();

        // 分片集合剔除失联实例，但全集成员保留，运维页仍能看到"已失联 + 角色 + 最后心跳"
        Assert.Empty(active);
        Assert.Contains("node-dead", cache.Sets[RedisInstanceRegistry.InstancesKey]);
        var dead = Assert.Single(instances);
        Assert.False(dead.Online);
        Assert.Equal("worker", dead.Role);
        Assert.Equal(now.AddMinutes(-10).ToUnixTimeSeconds(), dead.LastHeartbeatAt!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task 无心跳记录的僵尸成员应在读取时剔除()
    {
        var cache = new FakeCacheStore();
        var registry = Registry(cache);
        await registry.RegisterAsync("node-1", "worker");
        // 只有集合成员、没有心跳键：无法展示也无法分片（心跳键超过保留期后才会出现）
        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-ghost");

        var active = await registry.GetActiveInstancesAsync();
        Assert.Equal(["node-1"], active);
        Assert.DoesNotContain("node-ghost", cache.Sets[RedisInstanceRegistry.InstancesKey]);

        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-ghost");
        var instances = await registry.GetInstancesAsync();
        Assert.Single(instances);
        Assert.DoesNotContain("node-ghost", cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }

    [Fact]
    public async Task 注销应清理心跳与集合成员()
    {
        var cache = new FakeCacheStore();
        var registry = Registry(cache);
        await registry.RegisterAsync("node-1", "worker");

        await registry.UnregisterAsync("node-1");

        Assert.False(cache.Values.ContainsKey(RedisInstanceRegistry.HeartbeatKeyPrefix + "node-1"));
        Assert.Empty(cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }

    [Fact]
    public async Task 实例列表应稳定排序()
    {
        var cache = new FakeCacheStore();
        var registry = Registry(cache);
        foreach (var id in new[] { "node-c", "node-a", "node-b" })
        {
            await registry.RegisterAsync(id, "worker");
        }

        var active = await registry.GetActiveInstancesAsync();

        Assert.Equal(["node-a", "node-b", "node-c"], active);
    }

    [Fact]
    public async Task 空实例id应忽略()
    {
        var cache = new FakeCacheStore();
        var registry = Registry(cache);

        await registry.RegisterAsync(" ", "worker");
        await registry.UnregisterAsync("");

        Assert.Empty(cache.Values);
        Assert.Empty(cache.Sets);
    }

    [Fact]
    public async Task 实例明细应包含角色心跳与失联标记()
    {
        var cache = new FakeCacheStore();
        var now = DateTimeOffset.UtcNow;
        var registry = Registry(cache, new FixedTimeProvider(now));
        await registry.RegisterAsync("node-worker", "worker");
        // 心跳超出租约（90s）但键仍在：展示为"已失联"，保留角色与最后心跳
        await cache.SetAsync(RedisInstanceRegistry.HeartbeatKeyPrefix + "node-stale",
            new RedisInstanceRegistry.InstanceHeartbeat("api", now.AddMinutes(-5).ToUnixTimeSeconds()));
        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-stale");

        var instances = await registry.GetInstancesAsync();

        var worker = instances.Single(item => item.InstanceId == "node-worker");
        Assert.Equal("worker", worker.Role);
        Assert.True(worker.Online);
        Assert.NotNull(worker.LastHeartbeatAt);

        var stale = instances.Single(item => item.InstanceId == "node-stale");
        Assert.False(stale.Online);
        Assert.Equal("api", stale.Role);
        Assert.NotNull(stale.LastHeartbeatAt);
        // 明细路径不做主体清理：失联成员保留以便排障
        Assert.Contains("node-stale", cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }

    /// <summary>固定时钟（在线判定基于注入时钟，便于构造"超出租约"）</summary>
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
