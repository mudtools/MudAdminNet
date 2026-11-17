using System.Globalization;

namespace RuoYi.SharedKernel.Utils;

/// <summary>
/// 日期工具（hutool DateUtil 精简替代；系统统一时区 = 本地时区，日期格式 yyyy-MM-dd HH:mm:ss）
/// </summary>
public static class DateUtils
{
    /// <summary>默认日期时间格式（与源端 Jackson 格式一致）</summary>
    public const string DATE_TIME_PATTERN = "yyyy-MM-dd HH:mm:ss";

    /// <summary>默认日期格式</summary>
    public const string DATE_PATTERN = "yyyy-MM-dd";

    public static string Format(DateTime? dateTime, string pattern = DATE_TIME_PATTERN)
        => dateTime?.ToString(pattern, CultureInfo.InvariantCulture) ?? string.Empty;

    public static string Format(DateTimeOffset? dateTimeOffset, string pattern = DATE_TIME_PATTERN)
        => dateTimeOffset?.ToString(pattern, CultureInfo.InvariantCulture) ?? string.Empty;

    public static DateTime? Parse(string? text, string pattern = DATE_TIME_PATTERN)
        => DateTime.TryParseExact(text, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;

    /// <summary>获取当前时间的小时（对应 DateUtils.getTodayHour）</summary>
    public static int GetTodayHour(DateTime now) => now.Hour;

    /// <summary>获取当前时间的小时</summary>
    public static int GetTodayHour() => DateTime.Now.Hour;

    public static DateTime ToLocal(DateTime utc) => utc.ToLocalTime();
}