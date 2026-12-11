namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>办理时长格式化（对应源 DateUtils.formatBetweenBySecond）：按天/小时/分钟/秒拼接非零部分</summary>
public static class WorkflowDuration
{
    /// <summary>格式化创建到办结的时长；缺少任一端返回 null</summary>
    public static string? Format(DateTime? start, DateTime? end)
    {
        if (start is not { } from || end is not { } to)
        {
            return null;
        }

        var span = to - from;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var parts = new List<string>(4);
        if (span.Days > 0)
        {
            parts.Add($"{span.Days}天");
        }
        if (span.Hours > 0)
        {
            parts.Add($"{span.Hours}小时");
        }
        if (span.Minutes > 0)
        {
            parts.Add($"{span.Minutes}分钟");
        }
        if (span.Seconds > 0 || parts.Count == 0)
        {
            parts.Add($"{span.Seconds}秒");
        }
        return string.Concat(parts);
    }
}
