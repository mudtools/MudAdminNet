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

        // 切点若落在 surrogate pair 中间会撕裂 4 字节字符（emoji / CJK 扩展 B 生僻字），
        // 回退一位保证边界落在码点起始，避免落库出现孤立代理对（UTF-8 编码后变 U+FFFD）。
        var cut = max <= 3 ? max : max - 3;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return max <= 3 ? text[..cut] : string.Concat(text.AsSpan(0, cut), "...");
    }
}