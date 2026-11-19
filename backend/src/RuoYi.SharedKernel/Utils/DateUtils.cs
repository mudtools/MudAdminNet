using System.Globalization;
using System.Text.RegularExpressions;

namespace RuoYi.SharedKernel.Utils;

/// <summary>
/// 日期工具（hutool DateUtil 精简替代）：
/// 时刻类时间统一 UTC（Kind=Utc）；无偏移输入保持浮空（Kind=Unspecified），不猜测服务器时区。
/// </summary>
public static partial class DateUtils
{
    /// <summary>默认日期时间格式（对外展示格式；接口契约已改为 ISO 8601）</summary>
    public const string DATE_TIME_PATTERN = "yyyy-MM-dd HH:mm:ss";

    /// <summary>默认日期格式</summary>
    public const string DATE_PATTERN = "yyyy-MM-dd";

    public static string Format(DateTime? dateTime, string pattern = DATE_TIME_PATTERN)
        => dateTime?.ToString(pattern, CultureInfo.InvariantCulture) ?? string.Empty;

    public static string Format(DateTimeOffset? dateTimeOffset, string pattern = DATE_TIME_PATTERN)
        => dateTimeOffset?.ToString(pattern, CultureInfo.InvariantCulture) ?? string.Empty;

    public static DateTime? Parse(string? text, string pattern = DATE_TIME_PATTERN)
        => DateTime.TryParseExact(text, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;

    /// <summary>
    /// 解析入站时间（Query/表单）：支持 <c>yyyy-MM-dd</c>、<c>yyyy-MM-dd HH:mm:ss</c> 与 ISO 8601。
    /// 带偏移（Z / ±HH:mm）→ 转 UTC；无偏移 → 保留浮空（Unspecified）。
    /// <paramref name="IsDateOnly"/> 为 true 表示纯日期，供区间计算自动扩到次日。
    /// </summary>
    public static (DateTime Value, bool IsDateOnly)? TryParseDateTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var raw = text.Trim();

        if (DateTime.TryParseExact(raw, DATE_PATTERN, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
        {
            return (DateTime.SpecifyKind(dateOnly, DateTimeKind.Unspecified), true);
        }

        if (HasOffsetRegex().IsMatch(raw)
            && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offsetValue))
        {
            return (offsetValue.UtcDateTime, false);
        }

        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            return (DateTime.SpecifyKind(value, DateTimeKind.Unspecified), false);
        }

        return null;
    }

    /// <summary>确保值为 UTC：Local 转 UTC，Unspecified 视为 UTC（仅用于时刻型数据）</summary>
    public static DateTime EnsureUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    public static DateTime ToLocal(DateTime utc) => utc.ToLocalTime();

    /// <summary>是否带时区偏移（Z 或 ±HH:mm / ±HHmm）</summary>
    [GeneratedRegex(@"([zZ]|[+-]\d{2}:?\d{2})\s*$")]
    private static partial Regex HasOffsetRegex();
}
