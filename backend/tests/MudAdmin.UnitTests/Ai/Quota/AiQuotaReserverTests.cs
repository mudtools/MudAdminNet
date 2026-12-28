using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Quota;
namespace MudAdmin.UnitTests.Ai.Quota;

/// <summary>
/// AI 配额原子预留测试（docs/需求说明-05-AI.md，离线）：
/// 次数/token 双维度预扣、超限按维度拒绝且回滚本次、归还钳负、输出 token 追加、Redis 故障降级为 sys_ai_usage。
/// </summary>
public sealed class AiQuotaReserverTests
{
    private const long UserId = 9;
    private const string ModelKey = "gpt";

    private static AiQuotaReserver BuildReserver(IAtomicScript scripts, StubUsageStore usage)
        => new(scripts, usage, TimeProvider.System,
            Microsoft.Extensions.Options.Options.Create(new DisplayOptions()),
            NullLogger<AiQuotaReserver>.Instance);

    [Fact]
    public async Task E7_未超限时双维度累计()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 3, token: 100), 10, CancellationToken.None)).Allowed);
        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 3, token: 100), 10, CancellationToken.None)).Allowed);

        // 次数与 token 分离计数：次数 2、token 20
        Assert.Equal(2, cache.Counter($"ai:quota:{UserId}:{ModelKey}:"));
        Assert.Equal(20, cache.Counter($"ai:quota:t:{UserId}:{ModelKey}:"));
    }

    [Fact]
    public async Task E7_超过调用上限应拒绝并回滚本次()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 1), 0, CancellationToken.None)).Allowed);
        var rejected = await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 1), 0, CancellationToken.None);

        Assert.False(rejected.Allowed);
        Assert.Equal("call", rejected.RejectedDimension);
        Assert.Equal(1, cache.Counter($"ai:quota:{UserId}:{ModelKey}:"));
    }

    [Fact]
    public async Task E7_超过token上限应拒绝并回滚次数与token()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(token: 10), 6, CancellationToken.None)).Allowed);
        var rejected = await reserver.TryReserveAsync(UserId, ModelKey, Limit(token: 10), 5, CancellationToken.None);

        Assert.False(rejected.Allowed);
        Assert.Equal("token", rejected.RejectedDimension);
        // token 键回到 6；次数维度未启用（0 = 不限），不产生计数
        Assert.Equal(6, cache.Counter($"ai:quota:t:{UserId}:{ModelKey}:"));
        Assert.Equal(0, cache.Counter($"ai:quota:{UserId}:{ModelKey}:"));
    }

    [Fact]
    public async Task E7_失败归还后可继续使用()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 1, token: 10), 4, CancellationToken.None)).Allowed);
        await reserver.ReleaseAsync(UserId, ModelKey, 4, CancellationToken.None);
        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 1, token: 10), 4, CancellationToken.None)).Allowed);
    }

    [Fact]
    public async Task E7_归还到负数应被钳回零()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        // 键不存在时直接归还：DECR 得 -1 / DECRBY 得 -5 必须钳回 0，否则变相扩大当日配额
        await reserver.ReleaseAsync(UserId, ModelKey, 5, CancellationToken.None);
        Assert.Equal(0, cache.Counter($"ai:quota:{UserId}:{ModelKey}:"));
        Assert.Equal(0, cache.Counter($"ai:quota:t:{UserId}:{ModelKey}:"));
    }

    [Fact]
    public async Task E7_双维度均为0时不产生计数()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(), 100, CancellationToken.None)).Allowed);
        Assert.Empty(cache.Counters);
    }

    [Fact]
    public async Task E7_成功后按上游实返追加输出token()
    {
        var cache = new InMemoryCache();
        var reserver = BuildReserver(cache, new StubUsageStore());

        Assert.True((await reserver.TryReserveAsync(UserId, ModelKey, Limit(token: 100), 10, CancellationToken.None)).Allowed);
        await reserver.RecordOutputAsync(UserId, ModelKey, 7, CancellationToken.None);

        Assert.Equal(17, cache.Counter($"ai:quota:t:{UserId}:{ModelKey}:"));
    }

    [Fact]
    public async Task E7_Redis故障应降级为用量计数()
    {
        // 当日已用 3 次 / 上限 3：降级判定应拒绝
        var usage = new StubUsageStore { TodayCount = 3, TodayTokens = 0 };
        var reserver = BuildReserver(new ThrowingCache(), usage);
        var rejected = await reserver.TryReserveAsync(UserId, ModelKey, Limit(call: 3), 0, CancellationToken.None);

        Assert.False(rejected.Allowed);
        Assert.Equal("call", rejected.RejectedDimension);

        // 当日已用 2 次 / 上限 3：降级判定应放行
        var lenient = new StubUsageStore { TodayCount = 2, TodayTokens = 0 };
        Assert.True((await BuildReserver(new ThrowingCache(), lenient)
            .TryReserveAsync(UserId, ModelKey, Limit(call: 3), 0, CancellationToken.None)).Allowed);
    }

    [Fact]
    public async Task E7_Redis故障降级同样校验token()
    {
        var usage = new StubUsageStore { TodayCount = 0, TodayTokens = 8 };
        var reserver = BuildReserver(new ThrowingCache(), usage);

        var rejected = await reserver.TryReserveAsync(UserId, ModelKey, Limit(token: 10), 5, CancellationToken.None);

        Assert.False(rejected.Allowed);
        Assert.Equal("token", rejected.RejectedDimension);
    }

    /// <summary>构造不限来源的额度上限</summary>
    private static AiQuotaLimit Limit(int call = 0, int token = 0)
        => new(call, token, AiQuotaSource.ModelDefault);

    /// <summary>内存脚本桩：按「键数 + 参数个数」识别三种脚本并模拟 Redis 计数器语义。</summary>
    internal sealed class InMemoryCache : IAtomicScript
    {
        public Dictionary<string, long> Counters { get; } = [];

        /// <summary>按前缀汇总当日计数（离线单测固定同一天，只有一个键）</summary>
        public long Counter(string prefix)
            => Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(pair => pair.Value);

        public Task<long?> ExecuteAsync(RedisScript script, string[] keys, string[]? args = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(args);
            return script.Name switch
            {
                _ when script.Name == AiQuotaReserver.ReserveScript.Name && keys.Length == 2 && args.Length == 4
                    => Task.FromResult<long?>(Reserve(keys[0], keys[1], args)),
                _ when script.Name == AiQuotaReserver.ReleaseScript.Name && keys.Length == 2 && args.Length == 1
                    => Task.FromResult<long?>(Release(keys[0], keys[1], Parse(args[0]))),
                _ when script.Name == AiQuotaReserver.OutputScript.Name && keys.Length == 1 && args.Length == 2
                    => Task.FromResult<long?>(Add(keys[0], Parse(args[0]))),
                _ => throw new NotSupportedException("未知脚本")
            };
        }

        private long Reserve(string countKey, string tokenKey, string[] args)
        {
            var callLimit = Parse(args[0]);
            var tokenLimit = Parse(args[1]);
            var inputTokens = Parse(args[2]);

            if (callLimit != 0)
            {
                var c = Increment(countKey);
                if (c > callLimit)
                {
                    Decrement(countKey);
                    return 1;
                }
            }

            if (tokenLimit != 0 && inputTokens > 0)
            {
                var t = Add(tokenKey, inputTokens);
                if (t > tokenLimit)
                {
                    Add(tokenKey, -inputTokens);
                    if (callLimit != 0)
                    {
                        Decrement(countKey);
                    }

                    return 2;
                }
            }

            return 0;
        }

        private long Release(string countKey, string tokenKey, long inputTokens)
        {
            ClampAtZero(countKey, Decrement(countKey));
            ClampAtZero(tokenKey, Add(tokenKey, -inputTokens));
            return 0;
        }

        private long Increment(string key) => Counters[key] = Counters.GetValueOrDefault(key) + 1;

        private long Decrement(string key) => Counters[key] = Counters.GetValueOrDefault(key) - 1;

        private long Add(string key, long value) => Counters[key] = Counters.GetValueOrDefault(key) + value;

        private void ClampAtZero(string key, long value)
        {
            if (value < 0)
            {
                Counters[key] = 0;
            }
        }

        private static long Parse(string value) => long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>全部操作抛异常（模拟 Redis 不可用）</summary>
    private sealed class ThrowingCache : IAtomicScript
    {
        public Task<long?> ExecuteAsync(RedisScript script, string[] keys, string[]? args = null,
            CancellationToken ct = default)
            => throw new InvalidOperationException("redis down");
    }

    /// <summary>用量计数桩</summary>
    private sealed class StubUsageStore : IAiUsageStore
    {
        public int TodayCount { get; init; }

        public int TodayTokens { get; init; }

        public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default) => Task.CompletedTask;

        public Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default)
            => Task.FromResult(TodayCount);

        public Task<int> SumTodayTokensAsync(long userId, string modelKey, CancellationToken ct = default)
            => Task.FromResult(TodayTokens);
    }
}
