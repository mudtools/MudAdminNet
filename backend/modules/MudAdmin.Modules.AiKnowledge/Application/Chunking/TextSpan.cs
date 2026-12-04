namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>全文内的字符区间（左闭右开）；分块产出的坐标一律用它表达。</summary>
/// <param name="Start">起始偏移（含）。</param>
/// <param name="End">结束偏移（不含）。</param>
internal readonly record struct TextSpan(int Start, int End)
{
    public int Length => End - Start;

    public bool IsEmpty => End <= Start;
}

/// <summary>
/// 区间工具：各策略共用同一"空白收紧"口径，保证 <c>TextChunk</c> 的坐标契约可被统一断言。
/// <para>
/// 收紧只移动区间端点、绝不改动区间内部的字符，因此收紧后的区间仍是原文的精确子串，
/// 坐标不变量（<c>fullText[Start..End] == 正文</c>）由构造保证。
/// </para>
/// </summary>
internal static class TextSpans
{
    /// <summary>把 <c>[start, end)</c> 收紧到去掉首尾空白后的区间；全空白时返回空区间。</summary>
    public static TextSpan Trim(string source, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(source[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(source[end - 1]))
        {
            end--;
        }

        return new TextSpan(start, end);
    }
}
