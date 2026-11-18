using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;

namespace RuoYi.Infrastructure.Caching;

/// <summary>
/// 限流实现（对应源 @RateLimiter）：Redis 计数器 + 窗口过期。
/// 说明：复用 ICacheStore.IncrementAsync 的自增+过期语义，窗口在每次自增时续期（近似固定窗口），
/// 对"60 秒 1 次"这类验证码场景足够；需要严格固定窗口时改用 IAtomicScript 的 Lua 实现。
/// </summary>
public sealed class RedisRateLimiter(ICacheStore cache) : IRateLimiter
{
    public async Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
    {
        var current = await cache.IncrementAsync(key, window, ct);
        return current <= limit;
    }
}
