using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Notifications;

namespace RuoYi.Infrastructure.Caching;

/// <summary>
/// 限流实现（对应源 @RateLimiter）：Redis Lua 固定窗口。
/// 原子脚本一次完成 INCR + 首次 PEXPIRE，窗口从首次请求起算且不再续期——
/// 这才是固定窗口语义（此前用 INCR 后无条件 EXPIRE 会滑动续期，导致窗口无限延长）。
/// 计数器与过期时间在同一个脚本内完成，避免并发窗口穿越。
/// </summary>
public sealed class RedisRateLimiter(IAtomicScript script) : IRateLimiter
{
    /// <summary>固定窗口计数脚本：KEYS[1]=计数键，ARGV[1]=窗口毫秒</summary>
    private const string FixedWindowScript = """
        local current = redis.call('INCR', KEYS[1])
        if current == 1 then
            redis.call('PEXPIRE', KEYS[1], ARGV[1])
        end
        return current
        """;

    public async Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
    {
        var windowMs = Math.Max(1L, (long)window.TotalMilliseconds);
        var current = await script.ExecuteAsync(FixedWindowScript, [key],
            [windowMs.ToString(System.Globalization.CultureInfo.InvariantCulture)], ct);
        // 脚本返回空（键类型异常等）时放行，避免限流器故障引发全站 500
        return current is null || current <= limit;
    }
}
