using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 页码形状守卫（docs/需求说明-06-AI知识库.md §5.7/R8）：版面把 <c>number</c> 区域当页码，
/// 但同一个标签也会命中表格里的短数字（单价 <c>1</c>、年份 <c>2024</c>）。
/// <para>
/// 丢一行页码的代价是“少一行噪音”，丢一行表格数据的代价是“内容错误”，
/// 因此只有<b>明确长得像页码</b>的短文本才允许丢弃，其余一律降级为正文。
/// </para>
/// </summary>
internal static partial class PageNumberGuard
{
    /// <summary>页码文本长度上限：超过这个长度不可能是页码。</summary>
    private const int MaxLength = 16;

    /// <summary>页眉/页脚带的相对高度：上下各占页面高度的 12%。</summary>
    private const double MarginBandRatio = 0.12;

    [GeneratedRegex(@"^\d{1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex ArabicOnly();

    [GeneratedRegex(@"^[-\u2013\u2014]\s*\d{1,4}\s*[-\u2013\u2014]$", RegexOptions.CultureInvariant)]
    private static partial Regex ArabicDashed();

    [GeneratedRegex(@"^[ivxlcdm]{1,7}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Roman();

    [GeneratedRegex(@"^第\s*\d{1,4}\s*页(\s*共\s*\d{1,4}\s*页)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Chinese();

    [GeneratedRegex(@"^\d{1,4}\s*/\s*\d{1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex Slash();

    /// <summary>是否可直接丢弃的页码形状。</summary>
    public static bool IsPageNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var trimmed = text.Trim();
        if (trimmed.Length > MaxLength)
        {
            return false;
        }
        return ArabicOnly().IsMatch(trimmed)
               || ArabicDashed().IsMatch(trimmed)
               || Roman().IsMatch(trimmed)
               || Chinese().IsMatch(trimmed)
               || Slash().IsMatch(trimmed);
    }

    /// <summary>
    /// 形状 + 位置双判据：只有落在页眉/页脚带（上下各 <see cref="MarginBandRatio"/>）的短文本才算页码。
    /// <para>
    /// 只判形状会误删正文：表格里的单价 <c>1</c>、年份 <c>2024</c> 与页码形状完全一致，
    /// 但它们在页面中部。加位置条件后，“内容不丢”优先级真正兑现（docs/需求说明-06-AI知识库.md §5.7）。
    /// </para>
    /// </summary>
    /// <param name="text">区域文本</param>
    /// <param name="pageHeight">页面显示高（pt）；≤0 表示无几何，退化为只判形状</param>
    /// <param name="top">区域上边（pt）</param>
    /// <param name="bottom">区域下边（pt）</param>
    public static bool IsPageNumber(string? text, double pageHeight, double top, double bottom)
    {
        if (!IsPageNumber(text))
        {
            return false;
        }
        if (pageHeight <= 0)
        {
            return true;
        }
        var band = pageHeight * MarginBandRatio;
        return bottom <= band || top >= pageHeight - band;
    }
}
