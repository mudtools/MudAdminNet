using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Quota;

/// <summary>
/// AI 每日额度原子预留：Redis 预扣 + 归还（Lua 钳负），次数与 token 双维度独立判定。
/// 计数键按「用户 × 模型 × 展示时区日」切分，次数键与 token 键分离，TTL 两天（跨日界冗余，日切后自然产生新键）。
/// Redis 不可用时降级为 sys_ai_usage 当日计数（尽力而为，可能少量超卖，不阻断对话）。
/// </summary>
public sealed partial class AiQuotaReserver(
    IAtomicScript scripts,
    IAiUsageStore usageStore,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    ILogger<AiQuotaReserver> logger) : IAiQuotaReserver
{
    /// <summary>计数键 TTL：跨过日界仍有冗余，避免日切临界点读到空键</summary>
    private static readonly TimeSpan KeyTtl = TimeSpan.FromDays(2);

    internal static readonly RedisScript ReserveScript = new("ai-quota:reserve", """
        if ARGV[1] ~= '0' then
          local c = redis.call('INCR', KEYS[1])
          redis.call('EXPIRE', KEYS[1], ARGV[4])
          if c > tonumber(ARGV[1]) then
            redis.call('DECR', KEYS[1])
            return 1
          end
        end
        if ARGV[2] ~= '0' and tonumber(ARGV[3]) > 0 then
          local t = redis.call('INCRBY', KEYS[2], ARGV[3])
          redis.call('EXPIRE', KEYS[2], ARGV[4])
          if t > tonumber(ARGV[2]) then
            redis.call('DECRBY', KEYS[2], ARGV[3])
            if ARGV[1] ~= '0' then redis.call('DECR', KEYS[1]) end
            return 2
          end
        end
        return 0
        """, 2);

    internal static readonly RedisScript ReleaseScript = new("ai-quota:release", """
        local v = redis.call('DECR', KEYS[1]);
        if v < 0 then redis.call('INCR', KEYS[1]); end
        local t = redis.call('DECRBY', KEYS[2], ARGV[1]);
        if t < 0 then redis.call('INCRBY', KEYS[2], ARGV[1]); end
        return 0;
        """, 2);

    internal static readonly RedisScript OutputScript = new("ai-quota:output", """
        redis.call('INCRBY', KEYS[1], ARGV[1]);
        redis.call('EXPIRE', KEYS[1], ARGV[2]);
        return 0;
        """, 1);

    public async Task<AiQuotaReserveResult> TryReserveAsync(long userId, string modelKey, AiQuotaLimit limit,
        int inputTokens, CancellationToken ct = default)
    {
        var callLimit = Math.Max(0, limit.CallLimit);
        var tokenLimit = Math.Max(0, limit.TokenLimit);
        if (callLimit == 0 && tokenLimit == 0)
        {
            return AiQuotaReserveResult.Ok();
        }

        try
        {
            var code = await scripts.ExecuteAsync(ReserveScript, [Key(userId, modelKey), TokenKey(userId, modelKey)],
                [(callLimit == 0 ? "0" : callLimit.ToString(CultureInfo.InvariantCulture)),
                    (tokenLimit == 0 ? "0" : tokenLimit.ToString(CultureInfo.InvariantCulture)),
                    Math.Max(0, inputTokens).ToString(CultureInfo.InvariantCulture),
                    ((int)KeyTtl.TotalSeconds).ToString(CultureInfo.InvariantCulture)], ct);

            return code switch
            {
                1 => new AiQuotaReserveResult(false, "call", 0, 0),
                2 => new AiQuotaReserveResult(false, "token", 0, 0),
                _ => AiQuotaReserveResult.Ok()
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRedisDown(logger, ex, userId, modelKey);
            return await FallbackAsync(userId, modelKey, callLimit, tokenLimit, inputTokens, ct);
        }
    }

    public async Task ReleaseAsync(long userId, string modelKey, int inputTokens, CancellationToken ct = default)
    {
        try
        {
            await scripts.ExecuteAsync(ReleaseScript, [Key(userId, modelKey), TokenKey(userId, modelKey)],
                [Math.Max(0, inputTokens).ToString(CultureInfo.InvariantCulture)], ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 归还尽力而为：Redis 不可用时旧键会在 TTL 后消失，最多让当日配额偏紧一次
            Log.LogReleaseFailed(logger, ex, userId, modelKey);
        }
    }

    public async Task RecordOutputAsync(long userId, string modelKey, int outputTokens, CancellationToken ct = default)
    {
        if (outputTokens <= 0)
        {
            return;
        }

        try
        {
            await scripts.ExecuteAsync(OutputScript, [TokenKey(userId, modelKey)],
                [outputTokens.ToString(CultureInfo.InvariantCulture),
                    ((int)KeyTtl.TotalSeconds).ToString(CultureInfo.InvariantCulture)], ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogRecordOutputFailed(logger, ex, userId, modelKey);
        }
    }

    /// <summary>Redis 降级：以当日成功行计数判断是否放行（尽力而为，可能少量超卖）</summary>
    private async Task<AiQuotaReserveResult> FallbackAsync(long userId, string modelKey, int callLimit,
        int tokenLimit, int inputTokens, CancellationToken ct)
    {
        var usedCalls = callLimit > 0 ? await usageStore.CountTodayAsync(userId, modelKey, ct) : 0;
        if (callLimit > 0 && usedCalls + 1 > callLimit)
        {
            return new AiQuotaReserveResult(false, "call", Math.Max(0, callLimit - usedCalls), 0);
        }

        if (tokenLimit > 0)
        {
            var usedTokens = await usageStore.SumTodayTokensAsync(userId, modelKey, ct);
            if (usedTokens + inputTokens > tokenLimit)
            {
                return new AiQuotaReserveResult(false, "token", 0, Math.Max(0, tokenLimit - usedTokens));
            }
        }

        return AiQuotaReserveResult.Ok();
    }

    /// <summary>次数计数键：展示时区日界与 sys_ai_usage 看板/导出同源</summary>
    private string Key(long userId, string modelKey) => $"ai:quota:{userId}:{modelKey}:{Day()}";

    /// <summary>token 计数键：与次数键分离，避免 INCR/INCRBY 混用语义</summary>
    private string TokenKey(long userId, string modelKey) => $"ai:quota:t:{userId}:{modelKey}:{Day()}";

    private string Day()
    {
        var zone = displayOptions.Value.Resolve();
        return TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone)
            .ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Redis 配额预扣失败，降级为 sys_ai_usage 当日计数（用户 {UserId} / 模型 {ModelKey}）")]
        public static partial void LogRedisDown(ILogger logger, Exception exception, long userId, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 配额归还失败（用户 {UserId} / 模型 {ModelKey}），该键将在 TTL 后过期")]
        public static partial void LogReleaseFailed(ILogger logger, Exception exception, long userId, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 输出 token 实记失败（用户 {UserId} / 模型 {ModelKey}），仅影响当日统计口径")]
        public static partial void LogRecordOutputFailed(ILogger logger, Exception exception, long userId,
            string modelKey);
    }
}
