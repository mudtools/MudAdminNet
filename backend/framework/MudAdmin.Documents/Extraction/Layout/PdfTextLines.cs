using System.Text;

using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>页面文字单词（页面坐标：pt，左上原点，y 向下）。</summary>
internal sealed record PdfTextWord(string Text, double Left, double Top, double Right, double Bottom)
{
    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public double Height => Bottom - Top;

    public double Area => Math.Max(0, Right - Left) * Math.Max(0, Height);
}

/// <summary>行级文本（同 <see cref="PdfTextWord"/> 坐标系）。</summary>
internal sealed record PdfTextLine(string Text, double Left, double Top, double Right, double Bottom)
{
    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public double Area => Math.Max(0, Right - Left) * Math.Max(0, Bottom - Top);
}

/// <summary>
/// 文字层 → 单词/行（FR-A1/A2 共用）。仅旋转角为 0 的页可用：旋转页的文字坐标与渲染坐标
/// 不共线，重排会打乱顺序，调用方须保持 <c>page.Text</c>。
/// </summary>
internal static class PdfTextLines
{
    /// <summary>取页内单词并转换为 y 向下的页面坐标；旋转页返回空。</summary>
    public static IReadOnlyList<PdfTextWord> ExtractWords(Page page)
    {
        if (page.Rotation.Value != 0)
        {
            return [];
        }
        var height = page.Height;
        var words = new List<PdfTextWord>();
        foreach (var word in page.GetWords())
        {
            if (string.IsNullOrWhiteSpace(word.Text))
            {
                continue;
            }
            var box = word.BoundingBox;
            words.Add(new PdfTextWord(word.Text,
                box.Left, height - box.Top, box.Right, height - box.Bottom));
        }
        return words;
    }

    /// <summary>按竖向重叠 ≥ 较矮者一半聚成行；行按 top、行内按 left 排序并拼接文本。</summary>
    public static IReadOnlyList<PdfTextLine> GroupLines(IReadOnlyList<PdfTextWord> words)
    {
        if (words.Count == 0)
        {
            return [];
        }

        var bands = new List<List<PdfTextWord>>();
        foreach (var word in words.OrderBy(word => word.Top).ThenBy(word => word.Left))
        {
            var placed = false;
            foreach (var band in bands)
            {
                var top = band.Min(item => item.Top);
                var bottom = band.Max(item => item.Bottom);
                var overlap = Math.Min(bottom, word.Bottom) - Math.Max(top, word.Top);
                var minHeight = Math.Max(1, Math.Min(bottom - top, word.Height));
                if (overlap >= minHeight * 0.5)
                {
                    band.Add(word);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                bands.Add([word]);
            }
        }

        return [.. bands
            .Select(band => band.OrderBy(word => word.Left).ToList())
            .Select(band => new PdfTextLine(
                JoinWords(band),
                band.Min(word => word.Left),
                band.Min(word => word.Top),
                band.Max(word => word.Right),
                band.Max(word => word.Bottom)))
            .Where(line => line.Text.Length > 0)
            .OrderBy(line => line.Top)
            .ThenBy(line => line.Left)];
    }

    /// <summary>
    /// 单词拼接：中日韩字符之间不补空格（PDF 常逐字成词），其余按字符间距补空格。
    /// </summary>
    public static string JoinWords(IReadOnlyList<PdfTextWord> words)
    {
        var builder = new StringBuilder();
        PdfTextWord? previous = null;
        foreach (var word in words.OrderBy(item => item.Left))
        {
            if (previous is not null)
            {
                var gap = word.Left - previous.Right;
                if (gap > Math.Max(0.8, Math.Min(previous.Height, word.Height) * 0.15)
                    && !(IsCjk(previous.Text[^1]) && IsCjk(word.Text[0])))
                {
                    builder.Append(' ');
                }
            }
            builder.Append(word.Text);
            previous = word;
        }
        return builder.ToString().Trim();
    }

    private static bool IsCjk(char value)
        => value is >= '\u2E80' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFFEF';
}
