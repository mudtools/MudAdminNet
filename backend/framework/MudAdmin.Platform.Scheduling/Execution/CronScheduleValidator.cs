using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// Cron 语法校验实现（Quartz 表达式）：构造即校验，非法抛 FormatException。
/// 与调度配置门禁、执行端同步器使用同一判据，避免多处各写一套导致口径漂移。
/// </summary>
public sealed class CronScheduleValidator : ICronScheduleValidator
{
    public bool IsValid(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        try
        {
            _ = new CronExpression(expression);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
