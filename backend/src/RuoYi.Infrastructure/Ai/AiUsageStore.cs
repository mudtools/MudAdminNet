using FreeSql;

using Microsoft.Extensions.Options;

using RuoYi.Application.Ai.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// AI 用量存储（sys_ai_usage；docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 追加写 + 当日计数。计数与看板都用<b>展示时区</b>（<c>Display:TimeZone</c>）的日界，
/// 与导出/调度同源——否则 UTC 日界会让 UTC+8 用户的"今天"错位 8 小时。
/// </summary>
public sealed class AiUsageStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IAiUsageStore
{
    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
    {
        // 走 Insert 实体路径：雪花主键与 create_time/create_by 由审计 AOP 回填
        await fsql.Insert(new SysAiUsage
        {
            UserId = entry.UserId,
            ModelKey = entry.ModelKey,
            ModelName = entry.ModelName,
            SessionId = entry.SessionId,
            DegradedFrom = entry.DegradedFrom,
            InputTokens = entry.InputTokens,
            OutputTokens = entry.OutputTokens,
            DurationMs = entry.DurationMs,
            Success = entry.Success,
            Stream = entry.Stream
        }).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default)
    {
        var (start, end) = AiUsageWindows.Today(timeProvider, _zone);
        return (int)await fsql.Select<SysAiUsage>()
            .Where(a => a.UserId == userId && a.ModelKey == modelKey)
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end)
            .CountAsync(ct);
    }
}

/// <summary>
/// 日界窗口计算（展示时区的"今天"折算成 UTC 区间）：存储列一律 UTC，展示时区只影响窗口边界。
/// </summary>
internal static class AiUsageWindows
{
    /// <summary>展示时区"今天"对应的 UTC 区间（左闭右开）</summary>
    public static (DateTime StartUtc, DateTime EndUtc) Today(TimeProvider timeProvider, TimeZoneInfo zone)
        => DayWindow(timeProvider, zone, 0);

    /// <summary>展示时区"偏移 N 天的那一天"对应的 UTC 区间（offsetDays 为负表示往前）</summary>
    public static (DateTime StartUtc, DateTime EndUtc) DayWindow(TimeProvider timeProvider, TimeZoneInfo zone,
        int offsetDays)
    {
        var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone);
        var startLocal = new DateTime(local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified)
            .AddDays(offsetDays);

        return (TimeZoneInfo.ConvertTimeToUtc(startLocal, zone),
            TimeZoneInfo.ConvertTimeToUtc(startLocal.AddDays(1), zone));
    }
}
