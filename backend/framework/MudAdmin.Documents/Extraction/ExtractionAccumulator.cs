namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 抽取装配期的字符累计与截断标记（CB-2）：替代各格式抽取器之间传递的 <c>ref int totalChars</c>/<c>ref bool truncated</c>。
/// 字符阈值口径统一为「累计字符 &gt; MaxChars × 2 即截断」，由 <see cref="Add"/> 返回值告知调用方是否应立即停止装配；
/// 行数等非字符类上限由 <see cref="MarkTruncated"/> 直接置位。
/// </summary>
internal sealed class ExtractionAccumulator
{
    private readonly int _maxChars;

    public ExtractionAccumulator(int maxChars)
    {
        _maxChars = maxChars;
    }

    /// <summary>已累计字符数（含每段 +1 分隔符）。</summary>
    public int TotalChars { get; private set; }

    /// <summary>是否已触发截断标记（字符超限或行数超限）。</summary>
    public bool Truncated { get; private set; }

    /// <summary>累加一段文本的字符开销；超过字符阈值时置位并返回 false。</summary>
    public bool Add(int chars)
    {
        TotalChars += chars;
        if (TotalChars > _maxChars * 2)
        {
            Truncated = true;
            return false;
        }
        return true;
    }

    /// <summary>非字符类上限（如行数）触发时直接置位截断标记。</summary>
    public void MarkTruncated() => Truncated = true;
}
