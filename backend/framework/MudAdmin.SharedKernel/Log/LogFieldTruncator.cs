namespace MudAdmin.SharedKernel.Log;

/// <summary>
/// 日志字段截断（操作日志/登录日志/调度日志共用）：入库前按列宽收口，总长恒 ≤ max，
/// 杜绝超长字段导致插入失败整行丢失。
/// </summary>
public static class LogFieldTruncator
{
    public static string? Truncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max)
        {
            return text;
        }

        return max <= 3 ? text[..max] : string.Concat(text.AsSpan(0, max - 3), "...");
    }
}