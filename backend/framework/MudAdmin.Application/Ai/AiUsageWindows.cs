namespace MudAdmin.Application.Ai;

/// <summary>
/// 日界窗口计算（展示时区的"今天"折算成 UTC 区间）：存储列一律 UTC，展示时区只影响窗口边界。
/// AI 用量存储（Persistence）与看板读模型共用，避免窗口口径分叉。
/// </summary>
public static class AiUsageWindows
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