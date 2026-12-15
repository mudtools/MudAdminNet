using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// 触发计划解释器（GAP-6）：把触发配置翻译成未来若干次触发时刻与一句人话说明，
/// 供「AI 创建/修改任务」提案预检与表单提示共用同一判据。
/// 全部时刻按 UTC 计算与输出（系统时区只影响展示层，见 DisplayOptions.TimeZone）。
/// </summary>
public sealed class SchedulePlanExplainer(TimeProvider? timeProvider = null) : ISchedulePlanExplainer
{
    /// <summary>单次预览条数硬上限（与 AI 工具层的计划预览上限同口径，避免两处收敛不一致）</summary>
    private const int MaxFireTimes = 10;

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <inheritdoc />
    public SchedulePlanExplanationDto Explain(
        string triggerType,
        string? cronExpression,
        int? intervalSeconds,
        int count,
        DateTimeOffset? fromTimeUtc)
    {
        var requested = Math.Clamp(count <= 0 ? MaxFireTimes : count, 1, MaxFireTimes);
        var from = (fromTimeUtc ?? _timeProvider.GetUtcNow().UtcDateTime).ToUniversalTime();

        if (string.Equals(triggerType, "cron", StringComparison.OrdinalIgnoreCase))
        {
            return ExplainCron(cronExpression, requested, from);
        }

        if (string.Equals(triggerType, "interval", StringComparison.OrdinalIgnoreCase))
        {
            return ExplainInterval(intervalSeconds, requested, from);
        }

        return new SchedulePlanExplanationDto(
            TriggerType: triggerType,
            Expression: null,
            Valid: true,
            NextFireTimes: [],
            HumanReadableNote: string.Equals(triggerType, "manual", StringComparison.Ordinal)
                ? "手动触发任务没有固定计划，需要人工执行。"
                : $"暂不支持的触发类型：{triggerType}。");
    }

    private static SchedulePlanExplanationDto ExplainCron(string? cronExpression, int requested, DateTimeOffset from)
    {
        if (string.IsNullOrWhiteSpace(cronExpression))
        {
            return Failure("cron", cronExpression, "Cron 表达式不能为空");
        }

        CronExpression cron;
        try
        {
            // Quartz 默认按本机时区换算；契约要求输出 UTC，必须显式指定，否则不同部署时区会给出不同时刻
            cron = new CronExpression(cronExpression.Trim(), TimeZoneInfo.Utc);
        }
        catch (FormatException ex)
        {
            return Failure("cron", cronExpression, $"Cron 表达式无法解析：{ex.Message}");
        }

        var fires = new List<DateTimeOffset>();
        var cursor = from;
        for (var i = 0; i < requested; i++)
        {
            var next = cron.GetNextValidTimeAfter(cursor);
            if (next is null)
            {
                break;
            }

            fires.Add(next.Value);
            cursor = next.Value;
        }

        var note = fires.Count == 0
            ? "该 Cron 表达式在未来没有可触发时刻"
            : $"按 {cronExpression}，未来 {fires.Count} 次触发为 {Join(fires)}。";

        return new SchedulePlanExplanationDto("cron", cronExpression, true, [.. fires], note);
    }

    private static SchedulePlanExplanationDto ExplainInterval(int? intervalSeconds, int requested, DateTimeOffset from)
    {
        if (intervalSeconds is null or <= 0)
        {
            return Failure("interval", null, "固定间隔秒数必须大于 0");
        }

        var fires = Enumerable.Range(1, requested)
            .Select(i => from.AddSeconds(intervalSeconds.Value * i))
            .ToList();

        return new SchedulePlanExplanationDto(
            "interval",
            $"{intervalSeconds} 秒",
            true,
            [.. fires],
            $"每 {intervalSeconds} 秒执行一次，从 {FormatTime(from)} 起未来 {fires.Count} 次为 {Join(fires)}。");
    }

    private static SchedulePlanExplanationDto Failure(string triggerType, string? expression, string note) =>
        new(triggerType, expression, false, [], note);

    private static string Join(IReadOnlyList<DateTimeOffset> fires) =>
        string.Join("；", fires.Select(FormatTime));

    private static string FormatTime(DateTimeOffset value) =>
        value.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " UTC";
}
