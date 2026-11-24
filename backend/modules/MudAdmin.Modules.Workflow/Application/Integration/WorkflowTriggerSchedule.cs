using Quartz;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 定时触发器的 cron 计算（保存期校验与运行期推进共用）。
/// 时区为空按 UTC；cron 使用 Quartz 六段格式（秒 分 时 日 月 周）。
/// </summary>
public static class WorkflowTriggerSchedule
{
    /// <summary>校验并计算下一次触发时间；表达式非法抛业务异常</summary>
    public static DateTime ComputeNextFire(string? cron, string? timezone, DateTime fromUtc)
    {
        if (string.IsNullOrWhiteSpace(cron))
        {
            throw new DomainException("定时触发器缺少 cron 表达式");
        }

        CronExpression expression;
        try
        {
            expression = new CronExpression(cron.Trim(), ResolveTimeZone(timezone));
        }
        catch (FormatException ex)
        {
            throw new DomainException($"cron 表达式不合法：{ex.Message}");
        }

        return expression.GetNextValidTimeAfter(new DateTimeOffset(DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc)))
                   ?.UtcDateTime
               ?? throw new DomainException($"cron 表达式[{cron}]没有后续触发时间");
    }

    /// <summary>解析时区；空/未知时区回落到 UTC（保存期另有合法性校验）</summary>
    public static TimeZoneInfo ResolveTimeZone(string? timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
        {
            return TimeZoneInfo.Utc;
        }
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timezone.Trim());
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>时区是否可解析（保存期校验用）</summary>
    public static bool IsValidTimeZone(string? timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
        {
            return true;
        }
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timezone.Trim());
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
