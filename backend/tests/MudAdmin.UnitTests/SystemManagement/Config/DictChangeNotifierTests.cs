using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Persistence.FreeSql.Dictionaries;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>
/// 字典变更通知测试：版本自增 + 广播、无缓存通道降级、发布/读取失败不得影响主流程。
/// </summary>
public class DictChangeNotifierTests
{
    private static DictChangeNotifier CreateSubject(ICacheStore cache, IPubSubBus bus, bool configured = true)
        => new(cache, bus,
            Options.Create(new RedisOptions { Configuration = configured ? "localhost:6379" : string.Empty }),
            NullLogger<DictChangeNotifier>.Instance);

    [Fact]
    public async Task 未配置缓存通道时应返回零且不发布()
    {
        var cache = Substitute.For<ICacheStore>();
        var bus = Substitute.For<IPubSubBus>();

        var notifier = CreateSubject(cache, bus, configured: false);

        Assert.Equal(0, await notifier.NotifyChangedAsync(["sys_normal"]));
        Assert.Equal(0, await notifier.GetVersionAsync());
        await cache.DidNotReceiveWithAnyArgs().IncrementAsync(default!, default, default);
        await bus.DidNotReceiveWithAnyArgs().PublishAsync(default!, default!, default);
    }

    [Fact]
    public async Task 变更应递增版本并按去重类型发布()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.IncrementAsync(CacheConstants.SysDictVersionKey, null, Arg.Any<CancellationToken>()).Returns(7L);
        var bus = Substitute.For<IPubSubBus>();
        var notifier = CreateSubject(cache, bus);

        var version = await notifier.NotifyChangedAsync(["type_a", "type_a", " type_b "]);

        Assert.Equal(7L, version);
        await cache.Received(1).IncrementAsync(CacheConstants.SysDictVersionKey, null, Arg.Any<CancellationToken>());
        await bus.Received(1).PublishAsync(
            CacheConstants.SysDictChangedTopic,
            Arg.Is<string>(payload =>
                payload.Contains("\"version\":\"7\"", StringComparison.Ordinal) &&
                payload.Contains("type_a", StringComparison.Ordinal) &&
                payload.Contains("type_b", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 广播失败应被吞掉且不影响主流程()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.IncrementAsync(CacheConstants.SysDictVersionKey, null, Arg.Any<CancellationToken>()).Returns(3L);
        var bus = Substitute.For<IPubSubBus>();
        bus.PublishAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("redis down"));
        var notifier = CreateSubject(cache, bus);

        Assert.Equal(0, await notifier.NotifyChangedAsync(["sys_normal"]));
    }

    [Fact]
    public async Task 读取版本异常时应按未变更处理()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<long>(CacheConstants.SysDictVersionKey, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("redis down"));
        var notifier = CreateSubject(cache, Substitute.For<IPubSubBus>());

        Assert.Equal(0, await notifier.GetVersionAsync());
    }
}
