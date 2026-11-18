using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Modules.Demo.Controllers;

/// <summary>
/// 分布式锁演示（对应源 RedisLockController /demo/redisLock）：
/// 基于 IDistributedLock（Redis SET NX PX）；持锁时长与源端一致（10s / 8s），用于观察并发互斥。
/// </summary>
[ApiController]
[Route("demo/redisLock")]
[Authorize]
public sealed class DemoRedisLockController(IDistributedLock distributedLock) : ControllerBase
{
    /// <summary>声明式加锁演示（GET /demo/redisLock/testLock4j；源 @Lock4j(keys="#key")）</summary>
    [HttpGet("testLock4j")]
    public async Task<R<string?>> TestLock4j([FromQuery] string? key, [FromQuery] string? value,
        CancellationToken ct)
    {
        var lockKey = "demo:lock:" + key;
        await using var handle = await DemoLock.AcquireAsync(distributedLock, lockKey, TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(5), ct);

        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        return R.Ok(value);
    }

    /// <summary>编程式加锁演示（GET /demo/redisLock/testLock4jLockTemplate；30s 过期 / 5s 等待）</summary>
    [HttpGet("testLock4jLockTemplate")]
    public async Task<R<string?>> TestLock4jLockTemplate([FromQuery] string? key, [FromQuery] string? value,
        CancellationToken ct)
    {
        var lockKey = "demo:lock-template:" + key;
        await using var handle = await DemoLock.AcquireAsync(distributedLock, lockKey, TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(5), ct);

        await Task.Delay(TimeSpan.FromSeconds(8), ct);
        return R.Ok(value);
    }
}

/// <summary>限流演示（对应源 RedisRateLimiterController /demo/rateLimiter；窗口 10s、阈值 2）</summary>
[ApiController]
[Route("demo/rateLimiter")]
[Authorize]
public sealed class DemoRateLimiterController(IRateLimiter rateLimiter, ICurrentUser currentUser,
    IClientInfo clientInfo) : ControllerBase
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
    private const int Limit = 2;

    /// <summary>按登录用户限流（GET /demo/rateLimiter/test）</summary>
    [HttpGet("test")]
    public Task<R<string?>> Test([FromQuery] string? value, CancellationToken ct)
        => RunAsync("user:" + (currentUser.UserId?.ToString() ?? "anonymous"), value, ct);

    /// <summary>按 IP 限流（GET /demo/rateLimiter/testip）</summary>
    [HttpGet("testip")]
    public Task<R<string?>> TestIp([FromQuery] string? value, CancellationToken ct)
        => RunAsync("ip:" + (clientInfo.Ip ?? "unknown"), value, ct);

    /// <summary>全局限流（GET /demo/rateLimiter/testcluster）</summary>
    [HttpGet("testcluster")]
    public Task<R<string?>> TestCluster([FromQuery] string? value, CancellationToken ct)
        => RunAsync("cluster", value, ct);

    /// <summary>按 IP + 业务键限流（GET /demo/rateLimiter/testObj；源 key="#value"）</summary>
    [HttpGet("testObj")]
    public Task<R<string?>> TestObj([FromQuery] string? value, CancellationToken ct)
        => RunAsync("ip:" + (clientInfo.Ip ?? "unknown") + ":" + value, value, ct);

    private async Task<R<string?>> RunAsync(string key, string? value, CancellationToken ct)
    {
        var allowed = await rateLimiter.TryAcquireAsync("demo:rate:" + key, Window, Limit, ct);
        if (!allowed)
        {
            throw new ServiceException("访问过于频繁，请稍候再试");
        }
        return R.Ok(value);
    }
}

/// <summary>缓存演示（对应源 RedisCacheController /demo/cache；cacheable/cacheput/cachevict/expire 四态）</summary>
[ApiController]
[Route("demo/cache")]
[Authorize]
public sealed class DemoCacheController(ICacheStore cache) : ControllerBase
{
    /// <summary>仅当缓存不存在时写入并返回（源 @Cacheable；TTL 60s）</summary>
    [HttpGet("test1")]
    public async Task<R<string?>> Test1([FromQuery] string? key, [FromQuery] string? value, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(key))
        {
            return R.Ok(value);
        }

        var cacheKey = "demo:cache:" + key;
        var cached = await cache.GetAsync<string>(cacheKey, ct);
        if (cached is not null)
        {
            return R.Ok(cached);
        }

        await cache.SetAsync(cacheKey, value, TimeSpan.FromSeconds(60), ct);
        return R.Ok(value);
    }

    /// <summary>写入/覆盖缓存（源 @CachePut）</summary>
    [HttpGet("test2")]
    public async Task<R<string?>> Test2([FromQuery] string? key, [FromQuery] string? value, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(key))
        {
            await cache.SetAsync("demo:cache:" + key, value, TimeSpan.FromSeconds(60), ct);
        }
        return R.Ok(value);
    }

    /// <summary>清除缓存（源 @CacheEvict）</summary>
    [HttpGet("test3")]
    public async Task<R<string?>> Test3([FromQuery] string? key, [FromQuery] string? value, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(key))
        {
            await cache.RemoveAsync("demo:cache:" + key, ct);
        }
        return R.Ok(value);
    }

    /// <summary>设置 10s 过期并验证到期失效（源 test6：写入 → expire → 等待 → 比对）</summary>
    [HttpGet("test6")]
    public async Task<R<bool>> Test6([FromQuery] string? key, [FromQuery] string? value, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(key))
        {
            return R.Ok(false);
        }

        await cache.SetAsync(key, value, TimeSpan.FromSeconds(10), ct);
        await Task.Delay(TimeSpan.FromSeconds(11), ct);
        var cached = await cache.GetAsync<string>(key, ct);
        return R.Ok(string.Equals(value, cached, StringComparison.Ordinal));
    }
}

/// <summary>演示用锁句柄：获取失败抛业务异常，Dispose 时释放（对应源 LockTemplate.lock/releaseLock）</summary>
internal sealed class DemoLock(IDistributedLock distributedLock, string key, string token) : IAsyncDisposable
{
    public static async Task<DemoLock> AcquireAsync(IDistributedLock distributedLock, string key, TimeSpan expiry,
        TimeSpan wait, CancellationToken ct)
    {
        var token = Guid.NewGuid().ToString("N");
        var deadline = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < deadline)
        {
            if (await distributedLock.LockTakeAsync(key, token, expiry, ct))
            {
                return new DemoLock(distributedLock, key, token);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        }

        throw new ServiceException("业务处理中,请稍后再试");
    }

    public ValueTask DisposeAsync() => new(distributedLock.LockReleaseAsync(key, token));
}
