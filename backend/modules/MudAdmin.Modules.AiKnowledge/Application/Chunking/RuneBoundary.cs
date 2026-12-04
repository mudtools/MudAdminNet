namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 把切分位置从 UTF-16 代理对中间移开。
/// <para>
/// 分块尺寸以 UTF-16 code unit 计量，但边界应按字符对齐：emoji、CJK 扩展、历史文字等
/// BMP 外字符占两个 code unit，若切分点落在两者之间会得到孤立代理对（字符串非法，
/// tokenizer 归一化即抛异常，导致整篇索引失败而非降级）。
/// </para>
/// </summary>
internal static class RuneBoundary
{
    /// <summary>返回位于 <paramref name="index"/> 或之前最近的合法切分位置。</summary>
    internal static int AtOrBefore(string text, int index) =>
        index > 0
        && index < text.Length
        && char.IsHighSurrogate(text[index - 1])
        && char.IsLowSurrogate(text[index])
            ? index - 1
            : index;
}
