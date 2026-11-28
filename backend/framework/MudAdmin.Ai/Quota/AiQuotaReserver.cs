using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// AI 每日配额原子预留（E-7）：Redis <c>INCR</c> 预扣 + <c>DECR</c> 归还（Lua 钳负）。
/// 计数键按"用户 × 模型 × 展示时区日"切分，TTL 两天（跨日界冗余，日切后自然产生新键）。
/// Redis 不可用时降级为 sys_ai_usage 当日计数（尽力而为，可能少量超卖，不阻断对话）。
/// </summary>
public sealed partial class AiQuotaReserver(
    ICacheStore cache,
    IAtomicScript scripts,
    IAiUsageStore usageStore,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    ILogger<AiQuotaReserver> logger) : IAiQuotaReserver
{
    /// <summary>计数键 TTL：跨过日界仍有冗余，避免日切临界点读到空键</summary>
    private static readonly TimeSpan KeyTtl = TimeSpan.FromDays(2);

    /// <summary>DECR 归还并钳回 0（键过期后归还不得产生负计数，否则变相扩大配额）</summary>
    private const string ReleaseScript = "local v = redis.call('DECR', KEYS[1]); if v < 0 then redis.call('INCR', KEYS[1]); end; return 0;";

    public async Task<bool> TryReserveAsync(long userId, string modelKey, int dailyQuota,
        CancellationToken ct = default)
    {
        if (dailyQuota <= 0)
        {
            return true;
        }

        var key = Key(userId, modelKey);
        try
        {
            var count = await cache.IncrementAsync(key, KeyTtl, ct);
            if (count <= dailyQuota)
            {
                return true;
            }

            // 超限：立即归还本次预扣，保证"拒绝不留痕"
            await scripts.ExecuteAsync(ReleaseScript, [key], ct: ct);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRedisDown(logger, ex, userId, modelKey);
            var used = await usageStore.CountTodayAsync(userId, modelKey, ct);
            return used < dailyQuota;
        }
    }

    public async Task ReleaseAsync(long userId, string modelKey, CancellationToken ct = default)
    {
        try
        {
            await scripts.ExecuteAsync(ReleaseScript, [Key(userId, modelKey)], ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 归还尽力而为：Redis 不可用时旧键会在 TTL 后消失，最多让当日配额偏紧一次
            Log.LogReleaseFailed(logger, ex, userId, modelKey);
        }
    }

    /// <summary>配额计数键：展示时区日界与 sys_ai_usage 看板/导出同源</summary>
    private string Key(long userId, string modelKey)
    {
        var zone = displayOptions.Value.Resolve();
        var day = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return FormattableString.Invariant($"ai:quota:{userId}:{modelKey}:{day}");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Redis 配额预扣失败，降级为 sys_ai_usage 当日计数（用户 {UserId} / 模型 {ModelKey}）")]
        public static partial void LogRedisDown(ILogger logger, Exception exception, long userId, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 配额归还失败（用户 {UserId} / 模型 {ModelKey}），该键将在 TTL 后过期")]
        public static partial void LogReleaseFailed(ILogger logger, Exception exception, long userId, string modelKey);
    }
}
