namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 区域相邻上下文的统一取法：表格块与图片页块共用，避免两处各写一套截行规则而逐渐漂移。
/// </summary>
internal static class PrecedingText
{
    /// <summary>
    /// 取区域前的相邻正文（限长并吸附到行边界）：
    /// 结构化片段之间固定有一个分隔换行，先丢弃它，再向前吸附到最近换行之后，
    /// 保证返回的是完整的一行而不是被窗口切断的半句残文。
    /// </summary>
    public static string Resolve(string text, int regionStart, int size)
    {
        if (size <= 0 || regionStart <= 0)
        {
            return string.Empty;
        }

        var end = regionStart;
        if (text[end - 1] == '\n')
        {
            end--;
        }

        var start = Math.Max(0, end - size);
        // LastIndexOf 从 end-1 向前搜 end-start 个字符，等价于在 [start, end) 内找最后一个换行。
        var newline = end > start ? text.LastIndexOf('\n', end - 1, end - start) : -1;
        if (newline >= 0)
        {
            start = newline + 1;
        }

        return text[start..end].Trim();
    }
}
