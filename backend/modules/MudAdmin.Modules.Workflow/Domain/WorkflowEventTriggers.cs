using System.Globalization;
using System.Text.RegularExpressions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 事件触发时间计算（对应 flow_event_wait 的 trigger_type/trigger_interval 语义）：
/// AFTER = 相对基准时间的 ISO-8601 时长（PT5M / P1D）或纯秒数；
/// FIXED = `R{n}/&lt;时长&gt;` 固定间隔，次数缺省取 max_repeat_count；
/// POINT_IN_TIME = 绝对时间（yyyy-MM-dd HH:mm:ss 或 ISO-8601）。
/// </summary>
public static partial class WorkflowEventTriggers
{
    /// <summary>按触发策略计算首次触发时间；无法解析时抛业务异常</summary>
    /// <param name="zone">仅 POINT_IN_TIME 使用：按该时区解释用户输入的绝对时间；为空按 UTC</param>
    public static DateTime ComputeNextTrigger(string? triggerType, string? triggerInterval, DateTime baseline,
        int? maxRepeatCount = null, TimeZoneInfo? zone = null)
    {
        var type = (triggerType ?? WorkflowEventTriggerType.After).Trim().ToUpperInvariant();
        var interval = triggerInterval?.Trim();

        return type switch
        {
            WorkflowEventTriggerType.After => baseline + ParseDuration(interval),
            WorkflowEventTriggerType.Fixed => baseline + ParseFixedInterval(interval),
            WorkflowEventTriggerType.PointInTime => ParsePointInTime(interval, zone),
            _ => throw new DomainException($"不支持的事件触发策略[{triggerType}]")
        };
    }

    /// <summary>
    /// 计算下一次重复触发时间：仅 FIXED 策略支持重复，按间隔推进；
    /// 非 FIXED（AFTER / POINT_IN_TIME）或重复次数已达上限时返回 null（表示不再触发）。
    /// </summary>
    public static DateTime? ComputeFollowingTrigger(string? triggerType, string? triggerInterval, DateTime firedAt,
        int repeatCount, int? maxRepeatCount)
    {
        if (!string.Equals(triggerType?.Trim(), WorkflowEventTriggerType.Fixed, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (maxRepeatCount is { } max && repeatCount >= max)
        {
            return null;
        }

        return firedAt + ParseFixedInterval(triggerInterval);
    }

    /// <summary>FIXED 策略的重复次数（`R3/PT10M` 的 3；缺省取 maxRepeatCount）</summary>
    public static int? ParseFixedRepeatCount(string? triggerInterval, int? maxRepeatCount)
    {
        if (string.IsNullOrWhiteSpace(triggerInterval))
        {
            return maxRepeatCount;
        }

        var match = FixedRepeatRegex().Match(triggerInterval.Trim());
        return match.Success && int.TryParse(match.Groups[1].Value, out var count) ? count : maxRepeatCount;
    }

    /// <summary>解析 ISO-8601 时长（PT5M / P1DT2H / PT30S）或纯秒数</summary>
    public static TimeSpan ParseDuration(string? interval)
    {
        if (string.IsNullOrWhiteSpace(interval))
        {
            throw new DomainException("定时事件缺少触发间隔配置");
        }

        var text = interval.Trim();
        if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var seconds))
        {
            if (seconds <= 0)
            {
                throw new DomainException($"定时事件触发间隔必须大于 0[{text}]");
            }
            return TimeSpan.FromSeconds(seconds);
        }

        var match = IsoDurationRegex().Match(text);
        if (!match.Success)
        {
            throw new DomainException($"无法解析定时事件触发间隔[{text}]，请使用 ISO-8601（如 PT5M / P1DT2H）");
        }

        var days = ToInt(match.Groups["d"].Value);
        var hours = ToInt(match.Groups["h"].Value);
        var minutes = ToInt(match.Groups["m"].Value);
        var secs = ToInt(match.Groups["s"].Value);
        var span = new TimeSpan(days, hours, minutes, secs);
        if (span <= TimeSpan.Zero)
        {
            throw new DomainException($"定时事件触发间隔必须大于 0[{text}]");
        }
        return span;
    }

    /// <summary>FIXED 策略：去掉 `R{n}/` 前缀后按时长解析</summary>
    public static TimeSpan ParseFixedInterval(string? interval)
    {
        if (string.IsNullOrWhiteSpace(interval))
        {
            throw new DomainException("重复定时事件缺少触发间隔配置");
        }

        var text = interval.Trim();
        var match = FixedRepeatRegex().Match(text);
        return ParseDuration(match.Success ? text[match.Length..] : text);
    }

    /// <summary>解析绝对时间点：按节点时区解释后转 UTC；未配置时区按 UTC</summary>
    public static DateTime ParsePointInTime(string? value, TimeZoneInfo? zone = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException("绝对时间事件缺少触发时间配置");
        }

        var text = value.Trim();
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            parsed = DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
            return zone is null
                ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
                : TimeZoneInfo.ConvertTimeToUtc(parsed, zone);
        }
        throw new DomainException($"无法解析绝对触发时间[{text}]，请使用 yyyy-MM-dd HH:mm:ss");
    }

    private static int ToInt(string text)
        => int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;

    [GeneratedRegex(@"^R(?<count>\d+)?/", RegexOptions.IgnoreCase)]
    private static partial Regex FixedRepeatRegex();

    [GeneratedRegex(@"^P(?:(?<d>\d+)D)?(?:T(?:(?<h>\d+)H)?(?:(?<m>\d+)M)?(?:(?<s>\d+)S)?)?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex IsoDurationRegex();
}
