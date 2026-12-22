using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.RateLimiting;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// 限流实现：Redis Lua 固定窗口。
/// 原子脚本一次完成 INCR + 首次 PEXPIRE，窗口从首次请求起算且不再续期——
/// 这才是固定窗口语义（此前用 INCR 后无条件 EXPIRE 会滑动续期，导致窗口无限延长）。
/// 计数器与过期时间在同一个脚本内完成，避免并发窗口穿越。
/// 缓存不可用（首次安装向导未完成、Redis 连接中断/超时）时限流降级为放行：
/// 限流是防刷兜底而不是可用性前提，不能让一个横切加固点把 /auth/* 等公开端点变成 500。
/// </summary>
public sealed partial class RedisRateLimiter(IAtomicScript script, ILogger<RedisRateLimiter> logger) : IRateLimiter
{
    /// <summary>固定窗口计数脚本：KEYS[1]=计数键，ARGV[1]=窗口毫秒</summary>
    internal static readonly RedisScript FixedWindowScript = new("ratelimit:fixed-window", """
        local current = redis.call('INCR', KEYS[1])
        if current == 1 then
            redis.call('PEXPIRE', KEYS[1], ARGV[1])
        end
        return current
        """, 1);

    /// <summary>降级告警最小间隔：Redis 不可用时每个请求都会失败，避免同一原因刷满日志</summary>
    private const long FailureLogIntervalMs = 60_000;

    /// <summary>上次输出降级告警的单调时钟刻度（初始化为负区间，保证首次失败必有一条告警）</summary>
    private long _lastFailureLogTicks = -FailureLogIntervalMs;

    public async Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
    {
        var windowMs = Math.Max(1L, (long)window.TotalMilliseconds);
        long? current;
        try
        {
            current = await script.ExecuteAsync(FixedWindowScript, [key],
                [windowMs.ToString(System.Globalization.CultureInfo.InvariantCulture)], ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 缓存未配置/连接中断：放行并由调用方继续业务，异常只用于运维定位（限流能力已降级）
            LogDegraded(ex);
            return true;
        }

        // 脚本返回空（键类型异常等）时放行，避免限流器故障引发全站 500
        return current is null || current <= limit;
    }

    private void LogDegraded(Exception exception)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastFailureLogTicks);
        if (now - last < FailureLogIntervalMs)
        {
            return;
        }

        // 并发失败只放行一条告警：抢占失败说明其它请求已经报过这次降级
        if (Interlocked.CompareExchange(ref _lastFailureLogTicks, now, last) != last)
        {
            return;
        }

        Log.LogDegraded(logger, exception, (int)(FailureLogIntervalMs / 1000));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "限流已降级为放行：缓存连接不可用（未配置或连接中断）；同类告警 {IntervalSeconds} 秒内只记录一次")]
        public static partial void LogDegraded(ILogger logger, Exception exception, int intervalSeconds);
    }
}
