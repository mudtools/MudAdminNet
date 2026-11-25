using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// AI 配额原子预留测试（docs/ai-assistant-remediation-plan.md E-7，离线）：
/// 预扣未超限放行、超限拒绝且不留计数、归还钳负、Redis 故障降级为 sys_ai_usage 计数。
/// </summary>
public sealed class AiQuotaReserverTests
{
    private const long UserId = 9;

    private static AiQuotaReserver BuildReserver(ICacheStore cache, StubUsageStore usage)
        => new(cache, (IAtomicScript)cache, usage, TimeProvider.System,
            Microsoft.Extensions.Options.Options.Create(new DisplayOptions()),
            NullLogger<AiQuotaReserver>.Instance);

    [Fact]
    public async Task E7_未超限时预扣放行并累计()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 3, CancellationToken.None));
        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 3, CancellationToken.None));
        Assert.Equal(2, cache.Counters.Values.Single());
    }

    [Fact]
    public async Task E7_超过每日上限应拒绝且不留计数()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 1, CancellationToken.None));
        Assert.False(await reserver.TryReserveAsync(UserId, "gpt", 1, CancellationToken.None));

        // 拒绝时归还本次预扣：计数回到 1，不给下一次"偷走"额度
        Assert.Equal(1, cache.Counters.Values.Single());
    }

    [Fact]
    public async Task E7_失败归还后可继续使用()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 1, CancellationToken.None));
        await reserver.ReleaseAsync(UserId, "gpt", CancellationToken.None);
        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 1, CancellationToken.None));
    }

    [Fact]
    public async Task E7_归还到负数应被钳回零()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        // 键不存在时直接归还：DECR 得 -1 必须钳回 0，否则变相扩大当日配额
        await reserver.ReleaseAsync(UserId, "gpt", CancellationToken.None);
        Assert.Equal(0, cache.Counters.Values.Single());
    }

    [Fact]
    public async Task E7_Quota为0不限流不产生计数()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True(await reserver.TryReserveAsync(UserId, "gpt", 0, CancellationToken.None));
        Assert.Empty(cache.Counters);
    }

    [Fact]
    public async Task E7_Redis故障应降级为用量计数()
    {
        // 当日已用 3 次 / 上限 3：降级判定应拒绝
        var usage = new StubUsageStore { TodayCount = 3 };
        var reserver = BuildReserver(new ThrowingCache(), usage);

        Assert.False(await reserver.TryReserveAsync(UserId, "gpt", 3, CancellationToken.None));

        // 当日已用 2 次 / 上限 3：降级判定应放行
        var lenient = new StubUsageStore { TodayCount = 2 };
        var reserver2 = BuildReserver(new ThrowingCache(), lenient);

        Assert.True(await reserver2.TryReserveAsync(UserId, "gpt", 3, CancellationToken.None));
    }

    /// <summary>内存计数器（键模式断言用前缀聚合）</summary>
    internal sealed class InMemoryCache : ICacheStore, IAtomicScript
    {
        public Dictionary<string, long> Counters { get; } = [];

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => Task.FromResult(default(T));

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, T>>(new Dictionary<string, T>());

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default) => Task.FromResult(false);

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default) => Task.FromResult(false);

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(false);

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Counters[key] = Counters.GetValueOrDefault(key) + 1;
            return Task.FromResult(Counters[key]);
        }

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default) => Task.FromResult(default(T));

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<long?> ExecuteAsync(string script, string[] keys, string[]? args = null,
            CancellationToken ct = default)
        {
            if (!script.Contains("DECR", StringComparison.Ordinal))
            {
                throw new NotSupportedException("仅支持归还脚本");
            }

            var key = keys[0];
            var value = Counters.GetValueOrDefault(key) - 1;
            if (value < 0)
            {
                value = 0;
            }

            Counters[key] = value;
            return Task.FromResult<long?>(0);
        }
    }

    /// <summary>全部操作抛异常（模拟 Redis 不可用）</summary>
    private sealed class ThrowingCache : ICacheStore, IAtomicScript
    {
        private static void Fail() => throw new InvalidOperationException("redis down");

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(default(T));
        }

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult<IReadOnlyDictionary<string, T>>(new Dictionary<string, T>());
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Fail();
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            Fail();
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(false);
        }

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(false);
        }

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default)
        {
            Fail();
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(false);
        }

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(0L);
        }

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult(default(T));
        }

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Fail();
            return Task.CompletedTask;
        }

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
        {
            Fail();
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        public Task<long?> ExecuteAsync(string script, string[] keys, string[]? args = null,
            CancellationToken ct = default)
        {
            Fail();
            return Task.FromResult<long?>(null);
        }
    }

    /// <summary>用量计数桩</summary>
    private sealed class StubUsageStore : IAiUsageStore
    {
        public int TodayCount { get; init; }

        public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default) => Task.CompletedTask;

        public Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default)
            => Task.FromResult(TodayCount);
    }
}
