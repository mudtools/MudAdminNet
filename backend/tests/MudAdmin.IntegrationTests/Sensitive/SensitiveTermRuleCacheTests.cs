using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.IntegrationTests.Sensitive;

[Trait("Category", "Component")]
public class SensitiveTermRuleCacheTests
{
    [Fact]
    public async Task 冷启动失败后应在一秒退避期内复用空快照()
    {
        var reader = new ScriptedReader(
            _ => Task.FromException<IReadOnlyList<SensitiveTermRuleSnapshot>>(new InvalidOperationException("数据库暂不可用")),
            _ => Task.FromResult<IReadOnlyList<SensitiveTermRuleSnapshot>>([Snapshot("恢复后的规则")]));
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var provider = new ServiceCollection()
            .AddSingleton<ISensitiveTermRuleReader>(reader)
            .BuildServiceProvider();
        using var cache = new SensitiveTermRuleCache(
            provider.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<SensitiveTermRuleCache>.Instance);

        Assert.True((await cache.GetAsync()).IsEmpty);
        Assert.True((await cache.GetAsync()).IsEmpty);
        Assert.Equal(1, reader.CallCount);

        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.True((await cache.GetAsync()).IsEmpty);
        Assert.Equal(1, reader.CallCount);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("恢复后的规则", (await cache.GetAsync()).AllRules[0].Term);
        Assert.Equal(2, reader.CallCount);
    }

    [Fact]
    public async Task 刷新期间失效时应丢弃旧结果并重新读取()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SensitiveTermRuleSnapshot>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new ScriptedReader(
            _ => Task.FromResult<IReadOnlyList<SensitiveTermRuleSnapshot>>([Snapshot("旧规则")]),
            async ct =>
            {
                started.SetResult();
                return await release.Task.WaitAsync(ct);
            },
            _ => Task.FromResult<IReadOnlyList<SensitiveTermRuleSnapshot>>([Snapshot("最新规则")]));
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var provider = new ServiceCollection()
            .AddSingleton<ISensitiveTermRuleReader>(reader)
            .BuildServiceProvider();
        using var cache = new SensitiveTermRuleCache(
            provider.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<SensitiveTermRuleCache>.Instance);

        Assert.Equal("旧规则", (await cache.GetAsync()).AllRules[0].Term);
        clock.Advance(TimeSpan.FromSeconds(5));

        var refresh = cache.GetAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cache.Invalidate();
        release.SetResult([Snapshot("刷新期间的旧快照")]);

        Assert.Equal("最新规则", (await refresh).AllRules[0].Term);
        Assert.Equal(3, reader.CallCount);
    }

    private static SensitiveTermRuleSnapshot Snapshot(string term) =>
        new(1, term, $"#{term}#", true, null, null, null, null);

    private sealed class ScriptedReader(params Func<CancellationToken, Task<IReadOnlyList<SensitiveTermRuleSnapshot>>>[] handlers)
        : ISensitiveTermRuleReader
    {
        private readonly Queue<Func<CancellationToken, Task<IReadOnlyList<SensitiveTermRuleSnapshot>>>> _handlers = new(handlers);

        public int CallCount { get; private set; }

        public Task<IReadOnlyList<SensitiveTermRuleSnapshot>> ListAllAsync(CancellationToken ct = default)
        {
            CallCount++;
            return _handlers.Dequeue()(ct);
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; private set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public void Advance(TimeSpan amount) => UtcNow += amount;
    }
}
