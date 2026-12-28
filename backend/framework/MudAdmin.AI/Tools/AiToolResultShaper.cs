namespace MudAdmin.AI.Tools;

/// <summary>
/// 工具结果整形：文本摘要、异常脱敏与清单预算截断的共享口径，
/// 避免各工具服务复制同一套 token 成本控制逻辑。
/// </summary>
internal static class AiToolResultShaper
{
    /// <summary>消息摘要：超限只保留前 N 字符并追加省略号，控制单条文本 token 成本。</summary>
    public static string? Summarize(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        return text.Length <= maxChars ? text : text[..maxChars] + "…";
    }

    /// <summary>异常摘要：只保留首行（异常类型 + 消息），避免整段堆栈进入上下文。</summary>
    public static string? SummarizeException(string? exceptionInfo, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(exceptionInfo))
        {
            return null;
        }

        var firstLine = exceptionInfo.Split('\n', StringSplitOptions.TrimEntries)[0];
        return Summarize(firstLine, maxChars);
    }

    /// <summary>清单按上限截断并回报是否发生截断，总量由调用方自行统计。</summary>
    public static List<T> TakeBudgeted<T>(IReadOnlyList<T> source, int limit, out bool truncated)
    {
        truncated = source.Count > limit;
        return source.Take(limit).ToList();
    }
}
