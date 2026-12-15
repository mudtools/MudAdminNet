using MudAdmin.Infrastructure.Abstractions.Translation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Platform.Serialization.Translation;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.Platform.Storage.Serialization.Translation;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Platform.Serialization.Translation;

/// <summary>
/// ID 型翻译的批量缓存（docs/需求说明-01-系统基础设施.md）：
/// 冷/热命中、负缓存、分片、故障降级与开关关闭。
/// </summary>
public class TranslationProviderCacheTests
{
    private sealed class CountingCache : ICacheStore
    {
        private readonly Dictionary<string, object?> _store = [];

        public int GetManyCalls { get; private set; }

        public int SetManyCalls { get; private set; }

        public bool ThrowOnRead { get; set; }

        public bool ThrowOnWrite { get; set; }

        public int Count => _store.Count;

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(_store.TryGetValue(key, out var value) ? (T?)value : default);

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
        {
            GetManyCalls++;
            if (ThrowOnRead)
            {
                throw new InvalidOperationException("缓存不可用");
            }

            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (_store.TryGetValue(key, out var value) && value is T typed)
                {
                    result[key] = typed;
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, T>>(result);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            _store[key] = value;
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            SetManyCalls++;
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("缓存不可用");
            }

            foreach (var (key, value) in values)
            {
                _store[key] = value;
            }
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
            => Task.FromResult(_store.TryAdd(key, value));

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_store.Remove(key));

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_store.ContainsKey(key));

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(1L);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
        {
            var value = _store.TryGetValue(key, out var stored) ? (T?)stored : default;
            _store.Remove(key);
            return Task.FromResult(value);
        }

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class StubIdProvider(
        Dictionary<long, string?> values,
        ICacheStore cache,
        TranslationCacheOptions? options = null)
        : IdLookupTranslationProvider(cache, Options.Create(options ?? new TranslationCacheOptions()),
            NullLogger<IdLookupTranslationProvider>.Instance)
    {
        public int LoadCount { get; private set; }

        public List<long> LoadedIds { get; } = [];

        public override string TypeKey => "stub_id";

        public void Reset()
        {
            LoadCount = 0;
            LoadedIds.Clear();
        }

        protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct)
        {
            LoadCount++;
            LoadedIds.AddRange(ids);
            var found = ids.Where(values.ContainsKey).ToDictionary(id => id, id => values[id]);
            return Task.FromResult<IReadOnlyDictionary<long, string?>>(found);
        }
    }

    [Fact]
    public async Task 冷缓存应一次直查并批量回写()
    {
        var cache = new CountingCache();
        var provider = new StubIdProvider(new() { [1] = "甲", [2] = "乙", [3] = "丙" }, cache);

        var result = await provider.TranslateBatchAsync(["1", "2", "3"], null);

        Assert.Equal("丙", result["3"]);
        Assert.Equal(1, provider.LoadCount);
        Assert.Equal(1, cache.GetManyCalls);
        Assert.Equal(1, cache.SetManyCalls);
        Assert.Equal(3, cache.Count);
    }

    [Fact]
    public async Task 热缓存应零次直查()
    {
        var cache = new CountingCache();
        var provider = new StubIdProvider(new() { [1] = "甲", [2] = "乙" }, cache);
        await provider.TranslateBatchAsync(["1", "2"], null);
        provider.Reset();
        var readsBefore = cache.GetManyCalls;

        var result = await provider.TranslateBatchAsync(["1", "2", "2,1"], null);

        Assert.Equal(0, provider.LoadCount);
        Assert.Equal(readsBefore + 1, cache.GetManyCalls);
        Assert.Equal("乙,甲", result["2,1"]);
    }

    [Fact]
    public async Task 不存在的ID应写入负缓存且第二次不再直查()
    {
        var cache = new CountingCache();
        var provider = new StubIdProvider(new() { [1] = "甲" }, cache);

        var first = await provider.TranslateBatchAsync(["1", "9"], null);
        Assert.Equal(1, provider.LoadCount);
        Assert.False(first.ContainsKey("9"));
        // 正/负缓存 TTL 不同，分两次批量写入
        Assert.Equal(2, cache.SetManyCalls);

        provider.Reset();
        var second = await provider.TranslateBatchAsync(["1", "9"], null);

        Assert.Equal(0, provider.LoadCount);
        Assert.False(second.ContainsKey("9"));
    }

    [Fact]
    public async Task 缓存故障时应降级直查且不影响译文()
    {
        var cache = new CountingCache { ThrowOnRead = true, ThrowOnWrite = true };
        var provider = new StubIdProvider(new() { [1] = "甲" }, cache);

        var result = await provider.TranslateBatchAsync(["1"], null);

        Assert.Equal("甲", result["1"]);
        Assert.Equal(1, provider.LoadCount);
    }

    [Fact]
    public async Task 关闭缓存开关时不应访问缓存()
    {
        var cache = new CountingCache();
        var provider = new StubIdProvider(new() { [1] = "甲" }, cache,
            new TranslationCacheOptions { Enabled = false });

        var result = await provider.TranslateBatchAsync(["1"], null);

        Assert.Equal("甲", result["1"]);
        Assert.Equal(0, cache.GetManyCalls);
        Assert.Equal(0, cache.SetManyCalls);
    }

    [Fact]
    public async Task 超过分片上限时应多次直查且结果完整()
    {
        var cache = new CountingCache();
        var values = Enumerable.Range(1, 5).ToDictionary(id => (long)id, id => (string?)$"名称{id}");
        var provider = new StubIdProvider(values, cache, new TranslationCacheOptions { ChunkSize = 2 });

        var result = await provider.TranslateBatchAsync(["1", "2", "3", "4", "5"], null);

        Assert.Equal(3, provider.LoadCount);
        Assert.Equal("名称5", result["5"]);
        Assert.Equal(5, result.Count);
    }

    [Fact]
    public async Task 精确失效应删除对应翻译键()
    {
        var cache = new CountingCache();
        var invalidator = new TranslationCacheInvalidator(cache);
        var userNameKey = CacheConstants.TranslationKey(TranslationType.UserIdToName.ToKey(), 5);
        var deptKey1 = CacheConstants.TranslationKey(TranslationType.DeptIdToName.ToKey(), 1);
        var deptKey2 = CacheConstants.TranslationKey(TranslationType.DeptIdToName.ToKey(), 2);
        await cache.SetAsync(userNameKey, "旧账号", TimeSpan.FromMinutes(1));
        await cache.SetAsync(deptKey1, "旧部门", TimeSpan.FromMinutes(1));
        await cache.SetAsync(deptKey2, "旧部门2", TimeSpan.FromMinutes(1));

        await invalidator.InvalidateAsync(TranslationType.UserIdToName.ToKey(), 5);
        await invalidator.InvalidateAsync(TranslationType.DeptIdToName.ToKey(), [1L, 2L]);

        Assert.False(await cache.ExistsAsync(userNameKey));
        Assert.False(await cache.ExistsAsync(deptKey1));
        Assert.False(await cache.ExistsAsync(deptKey2));
    }
}
