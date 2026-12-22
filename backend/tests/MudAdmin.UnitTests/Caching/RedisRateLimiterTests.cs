using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Caching.Redis;

using NSubstitute;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// 限流器故障降级：生产日志证据——未完成安装向导时 Redis:Configuration 为空，
/// POST /auth/logout 直接在限流环节抛 InvalidOperationException 返回 500。
/// 缓存不可用属于"限流能力降级"，必须放行并留下一条可运维定位的告警，不能把横切加固点变成全站 500。
/// </summary>
public sealed class RedisRateLimiterTests
{
    private static IAtomicScript Script(long? result)
    {
        var script = Substitute.For<IAtomicScript>();
        script.ExecuteAsync(Arg.Any<RedisScript>(), Arg.Any<string[]>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        return script;
    }

    [Theory]
    [InlineData(1L, 5, true)]
    [InlineData(5L, 5, true)]
    [InlineData(6L, 5, false)]
    public async Task 固定窗口计数值应决定放行与拒绝(long current, int limit, bool expected)
    {
        var limiter = new RedisRateLimiter(Script(current), new RecordingLogger<RedisRateLimiter>());

        Assert.Equal(expected, await limiter.TryAcquireAsync("rate:/auth/login:1.2.3.4",
            TimeSpan.FromSeconds(60), limit));
    }

    [Fact]
    public async Task 脚本无返回值时应放行()
    {
        var limiter = new RedisRateLimiter(Script(null), new RecordingLogger<RedisRateLimiter>());

        Assert.True(await limiter.TryAcquireAsync("rate:/auth/login:1.2.3.4", TimeSpan.FromSeconds(60), 5));
    }

    [Fact]
    public async Task 缓存未配置时应放行且同类告警只记录一次()
    {
        var script = Substitute.For<IAtomicScript>();
        script.ExecuteAsync(Arg.Any<RedisScript>(), Arg.Any<string[]>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<long?>(new InvalidOperationException(
                "尚未配置缓存连接（Redis:Configuration）：请先完成安装向导，或由运维在部署配置中填写")));
        var logger = new RecordingLogger<RedisRateLimiter>();
        var limiter = new RedisRateLimiter(script, logger);

        Assert.True(await limiter.TryAcquireAsync("rate:/auth/logout:1.2.3.4", TimeSpan.FromSeconds(60), 30));
        Assert.True(await limiter.TryAcquireAsync("rate:/auth/logout:1.2.3.4", TimeSpan.FromSeconds(60), 30));

        var message = Assert.Single(logger.Messages);
        Assert.Contains("Warning", message, StringComparison.Ordinal);
        Assert.Contains("限流已降级为放行", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 请求取消应原样抛出而不是降级放行()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var script = Substitute.For<IAtomicScript>();
        script.ExecuteAsync(Arg.Any<RedisScript>(), Arg.Any<string[]>(), Arg.Any<string[]?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<long?>(cts.Token));
        var limiter = new RedisRateLimiter(script, new RecordingLogger<RedisRateLimiter>());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            limiter.TryAcquireAsync("rate:/auth/logout:1.2.3.4", TimeSpan.FromSeconds(60), 30, cts.Token));
    }
}
