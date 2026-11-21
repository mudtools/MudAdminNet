using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Infrastructure.Scheduling.Semantics;
using RuoYi.SharedKernel.Options;

namespace RuoYi.UnitTests;

/// <summary>
/// Redis 实例注册表测试（docs §5.7 静态分片）：心跳注册/续约、过期成员惰性剔除、注销、排序稳定。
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

    private static RedisInstanceRegistry Registry(FakeCacheStore cache)
        => new(cache, Options.Create(new SchedulingOptions
        {
            InstanceId = "node-1",
            InstanceLeaseSeconds = 90,
        }), TimeProvider.System);

    [Fact]
    public async Task 注册应写心跳与实例集合()
    {
        var cache = new FakeCacheStore();
        await Registry(cache).RegisterAsync("node-1", "worker");

        Assert.True(cache.Values.ContainsKey(RedisInstanceRegistry.HeartbeatKeyPrefix + "node-1"));
        Assert.Contains("node-1", cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }

    [Fact]
    public async Task 心跳过期的实例应被剔除()
    {
        var cache = new FakeCacheStore();
        var registry = Registry(cache);
        await registry.RegisterAsync("node-1", "worker");
        // 手工加入只有集合成员、没有心跳的"已下线"实例
        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-dead");

        var active = await registry.GetActiveInstancesAsync();

        Assert.Equal(["node-1"], active);
        Assert.DoesNotContain("node-dead", cache.Sets[RedisInstanceRegistry.InstancesKey]);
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
        var registry = Registry(cache);
        await registry.RegisterAsync("node-worker", "worker");
        await cache.SetAddAsync(RedisInstanceRegistry.InstancesKey, "node-dead");

        var instances = await registry.GetInstancesAsync();

        var worker = instances.Single(item => item.InstanceId == "node-worker");
        Assert.Equal("worker", worker.Role);
        Assert.True(worker.Online);
        Assert.NotNull(worker.LastHeartbeatAt);

        var dead = instances.Single(item => item.InstanceId == "node-dead");
        Assert.False(dead.Online);
        Assert.Equal(RedisInstanceRegistry.UnknownRole, dead.Role);
        Assert.Null(dead.LastHeartbeatAt);
        // 明细路径不做惰性清理：失联成员保留以便排障
        Assert.Contains("node-dead", cache.Sets[RedisInstanceRegistry.InstancesKey]);
    }
}
