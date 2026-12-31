using System.Globalization;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.AI.Automation;

/// <summary>
/// AI 自动任务的执行计划换算与反解析（后端单一实现）：
/// 前端只提交频率结构（每天/每周/每月/自定义/仅手动），Cron 由本类生成与还原，
/// 避免前端复写 Quartz 语义导致前后端口径漂移。
/// </summary>
public static class AiAutoTaskSchedule
{
    /// <summary>每天</summary>
    public const string KindDaily = "daily";

    /// <summary>每周</summary>
    public const string KindWeekly = "weekly";

    /// <summary>每月</summary>
    public const string KindMonthly = "monthly";

    /// <summary>自定义 Cron</summary>
    public const string KindCustom = "custom";

    /// <summary>仅手动</summary>
    public const string KindManual = "manual";

    /// <summary>Quartz 星期名字（下标 0 = 周一，与 WeekDay 1~7 对应）</summary>
    private static readonly string[] WeekDayNames = ["MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN"];

    private static readonly Regex TimePattern = new(@"^([01]\d|2[0-3]):([0-5]\d)$", RegexOptions.CultureInvariant);

    private static readonly Regex DailyPattern = new(@"^0 (\d{1,2}) (\d{1,2}) \* \* \?$", RegexOptions.CultureInvariant);

    private static readonly Regex WeeklyPattern = new(@"^0 (\d{1,2}) (\d{1,2}) \? \* (MON|TUE|WED|THU|FRI|SAT|SUN)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex MonthlyPattern = new(@"^0 (\d{1,2}) (\d{1,2}) (\d{1,2}) \* \?$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// 把前端计划结构换算为 sys_job 的 triggerType / cronExpression。
    /// 失败返回 false 且 error 为可读中文原因（不抛异常，供预览与保存共用）。
    /// </summary>
    public static bool TryBuild(AiAutoTaskScheduleBo? schedule, ICronScheduleValidator? validator,
        out string triggerType, out string? cronExpression, out string? error)
    {
        triggerType = CustomJobTriggerTypes.Manual;
        cronExpression = null;
        error = null;
        if (schedule is null || string.IsNullOrWhiteSpace(schedule.Kind))
        {
            error = "请选择执行时间";
            return false;
        }

        var kind = schedule.Kind.Trim().ToLowerInvariant();
        if (kind == KindManual)
        {
            return true;
        }

        if (kind == KindCustom)
        {
            var custom = schedule.CustomCron?.Trim();
            if (string.IsNullOrEmpty(custom))
            {
                error = "请填写 Cron 表达式";
                return false;
            }

            if (custom.Length > CustomJobConstants.MaxCronExpressionLength)
            {
                error = $"Cron 表达式不能超过 {CustomJobConstants.MaxCronExpressionLength} 个字符";
                return false;
            }

            if (validator is not null && !validator.IsValid(custom))
            {
                error = "Cron 表达式非法";
                return false;
            }

            triggerType = CustomJobTriggerTypes.Cron;
            cronExpression = custom;
            return true;
        }

        if (!TryParseTime(schedule.Time, out var hour, out var minute))
        {
            error = "请选择执行时间";
            return false;
        }

        switch (kind)
        {
            case KindDaily:
                triggerType = CustomJobTriggerTypes.Cron;
                cronExpression = $"0 {minute} {hour} * * ?";
                return true;

            case KindWeekly:
                if (schedule.WeekDay is not (>= 1 and <= 7))
                {
                    error = "请选择星期几";
                    return false;
                }

                triggerType = CustomJobTriggerTypes.Cron;
                cronExpression = $"0 {minute} {hour} ? * {WeekDayNames[schedule.WeekDay.Value - 1]}";
                return true;

            case KindMonthly:
                if (schedule.DayOfMonth is not (>= 1 and <= 31))
                {
                    error = "请选择每月日期（1~31）";
                    return false;
                }

                triggerType = CustomJobTriggerTypes.Cron;
                cronExpression = $"0 {minute} {hour} {schedule.DayOfMonth.Value} * ?";
                return true;

            default:
                error = $"不支持的执行计划类型：{schedule.Kind}";
                return false;
        }
    }

    /// <summary>
    /// 把已落库的 triggerType/cronExpression 还原为交互层结构：
    /// 命中每天/每周/每月模板则拆出结构化字段，否则落 custom 原样保留 Cron；仅手动/空值保持 manual。
    /// </summary>
    public static AiAutoTaskScheduleDto Parse(string? triggerType, string? cronExpression)
    {
        if (!string.Equals(triggerType, CustomJobTriggerTypes.Cron, StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(triggerType, CustomJobTriggerTypes.Manual, StringComparison.OrdinalIgnoreCase)
                ? new AiAutoTaskScheduleDto(KindManual, null, null, null, null)
                : new AiAutoTaskScheduleDto(KindCustom, null, null, null, cronExpression);
        }

        var cron = cronExpression?.Trim();
        if (string.IsNullOrEmpty(cron))
        {
            return new AiAutoTaskScheduleDto(KindCustom, null, null, null, null);
        }

        var daily = DailyPattern.Match(cron);
        if (daily.Success && TryRange(daily.Groups[2].Value, 0, 23, out var h1)
            && TryRange(daily.Groups[1].Value, 0, 59, out var m1))
        {
            return new AiAutoTaskScheduleDto(KindDaily, FormatTime(h1, m1), null, null, null);
        }

        var weekly = WeeklyPattern.Match(cron);
        if (weekly.Success && TryRange(weekly.Groups[2].Value, 0, 23, out var h2)
            && TryRange(weekly.Groups[1].Value, 0, 59, out var m2))
        {
            var index = Array.IndexOf(WeekDayNames, weekly.Groups[3].Value);
            if (index >= 0)
            {
                return new AiAutoTaskScheduleDto(KindWeekly, FormatTime(h2, m2), index + 1, null, null);
            }
        }

        var monthly = MonthlyPattern.Match(cron);
        if (monthly.Success && TryRange(monthly.Groups[2].Value, 0, 23, out var h3)
            && TryRange(monthly.Groups[1].Value, 0, 59, out var m3)
            && TryRange(monthly.Groups[3].Value, 1, 31, out var day))
        {
            return new AiAutoTaskScheduleDto(KindMonthly, FormatTime(h3, m3), null, day, null);
        }

        return new AiAutoTaskScheduleDto(KindCustom, null, null, null, cron);
    }

    private static bool TryParseTime(string? time, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        var match = TimePattern.Match(time?.Trim() ?? string.Empty);
        if (!match.Success)
        {
            return false;
        }

        hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        minute = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return true;
    }

    private static bool TryRange(string raw, int min, int max, out int value)
    {
        value = 0;
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        if (parsed < min || parsed > max)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static string FormatTime(int hour, int minute)
        => $"{hour:D2}:{minute:D2}";
}
