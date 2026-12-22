using MudAdmin.Documents.Extraction.Layout;

using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 混合页（一页内部分文字层可信、部分乱码）的分流与拼接：整页识别后保留可信文字行、丢弃乱码行，
/// 识别行只在没有可信文字覆盖的位置补入，同一条文字只出现一次。乱码判定复用
/// <see cref="PdfGarbledTextDetector"/>，输出顺序仍由版面阅读序决定。
/// </summary>
internal static class PdfMixedPageText
{
    /// <summary>识别行覆盖可信文字行的面积占比达到该值即视为同一行，不再重复收录。</summary>
    private const double DedupeOverlapRatio = 0.5;

    /// <summary>字体编码型乱码行的最小字符数：短行（页码、分隔符等）不参与，避免误把正常页当混合页。</summary>
    private const int MinFontGarbledLineChars = 8;

    /// <summary>是否存在“部分行可信、部分行乱码”的混合特征（仅字符级，用于纯函数场景与单测）。</summary>
    public static bool IsMixed(IReadOnlyList<TextSpan> spans) => HasGarbledLine(spans, null);

    /// <summary>混合页判定：字符级乱码或字体编码损坏任一命中即算乱码行。</summary>
    public static bool IsMixed(Page page, IReadOnlyList<TextSpan> spans) => HasGarbledLine(spans, page);

    private static bool HasGarbledLine(IReadOnlyList<TextSpan> spans, Page? page)
    {
        var lines = PdfTextLines.GroupLines(spans);
        if (lines.Count < 2)
        {
            return false;
        }
        var reliable = lines.Count(line => !IsGarbledLine(line, page));
        return reliable > 0 && reliable < lines.Count;
    }

    /// <summary>
    /// 单行是否乱码：字符级直接命中；否则在提供页面时按行复算字体编码
    /// （子集字体下整页 ASCII 标点占比高但含 CJK 不触发整页判定），字符数低于下限的行跳过。
    /// </summary>
    private static bool IsGarbledLine(TextLine line, Page? page)
    {
        if (PdfGarbledTextDetector.IsGarbledText(line.Text))
        {
            return true;
        }
        if (page is null || line.Text.Length < MinFontGarbledLineChars)
        {
            return false;
        }
        var height = page.Height;
        var letters = page.Letters
            .Select(letter =>
            {
                var box = letter.BoundingBox;
                return (Glyph: new PdfTextGlyph(letter.Value, letter.FontName),
                    X: (box.Left + box.Right) / 2, Y: height - (box.Top + box.Bottom) / 2);
            })
            .ToList();
        var inside = letters
            .Where(letter => Contains(line, letter.X, letter.Y))
            .Select(letter => letter.Glyph)
            .ToList();
        return inside.Count >= MinFontGarbledLineChars
            && PdfGarbledTextDetector.IsGarbledByFontEncoding(inside, MinFontGarbledLineChars);
    }

    /// <summary>可信文字片段 + 乱码区域的识别片段（同一行只保留一份）；不提供页面时只做字符级判定。</summary>
    public static List<TextSpan> Merge(IReadOnlyList<TextSpan> textLayerSpans, IReadOnlyList<TextSpan> ocrSpans)
        => Merge(null, textLayerSpans, ocrSpans);

    /// <summary>可信文字片段 + 乱码区域的识别片段（同一行只保留一份），乱码行判定含字体编码。</summary>
    public static List<TextSpan> Merge(Page? page, IReadOnlyList<TextSpan> textLayerSpans,
        IReadOnlyList<TextSpan> ocrSpans)
    {
        var garbledBoxes = PdfTextLines.GroupLines(textLayerSpans)
            .Where(line => IsGarbledLine(line, page))
            .ToList();
        if (garbledBoxes.Count == 0)
        {
            return [.. textLayerSpans];
        }

        var kept = textLayerSpans
            .Where(span => !garbledBoxes.Any(box => Contains(box, span.CenterX, span.CenterY)))
            .ToList();
        var merged = new List<TextSpan>(kept.Count + ocrSpans.Count);
        merged.AddRange(kept);
        foreach (var ocrSpan in ocrSpans)
        {
            if (!kept.Any(text => OverlapRatio(text, ocrSpan) >= DedupeOverlapRatio))
            {
                merged.Add(ocrSpan);
            }
        }
        return merged;
    }

    /// <summary>合并片段拼页文本（无版面时的兜底顺序：自上而下、自左而右）。</summary>
    public static string BuildPageText(IReadOnlyList<TextSpan> spans)
        => string.Join('\n', PdfTextLines.GroupLines(spans).Select(line => line.Text));

    private static bool Contains(TextLine box, double x, double y)
        => x >= box.Left && x <= box.Right && y >= box.Top && y <= box.Bottom;

    private static double OverlapRatio(TextSpan first, TextSpan second)
    {
        var overlap = Math.Max(0, Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left))
                     * Math.Max(0, Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Top, second.Top));
        return second.Area <= 0 ? 0 : overlap / second.Area;
    }
}
