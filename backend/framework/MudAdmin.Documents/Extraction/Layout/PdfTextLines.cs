using System.Text;

using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 文字层 → 片段/行（与 OCR 行框共用 <see cref="TextSpan"/>）。
/// <para>
/// <b>旋转页不再跳过</b>（docs/需求说明-06-AI知识库.md §4.2）：PdfPig 已把字母坐标与 <c>page.Width/Height</c>
/// 一并折算成显示坐标（实测 `/Rotate 90` 的 A4 页：`W=842 H=595`，字母落在 842×595 内，
/// 渲染 PNG 1755×1240 = 842×595@150DPI）。旧实现里的 <c>Rotation != 0 → return []</c>
/// 是基于“坐标不共线”的错判，导致横向页既无重排也无坐标。
/// </para>
/// </summary>
internal static class PdfTextLines
{
    /// <summary>取页内单词并转换为 y 向下的显示坐标（已含 <c>/Rotate</c> 折算）。</summary>
    public static IReadOnlyList<TextSpan> ExtractWords(Page page)
    {
        var height = page.Height;
        var words = new List<TextSpan>();
        foreach (var word in page.GetWords())
        {
            if (string.IsNullOrWhiteSpace(word.Text))
            {
                continue;
            }
            var box = word.BoundingBox;
            words.Add(new TextSpan(word.Text,
                box.Left, height - box.Top, box.Right, height - box.Bottom));
        }
        return words;
    }

    /// <summary>按竖向重叠 ≥ 较矮者一半聚成行；行按 top、行内按 left 排序并拼接文本。</summary>
    public static IReadOnlyList<TextLine> GroupLines(IReadOnlyList<TextSpan> spans)
    {
        if (spans.Count == 0)
        {
            return [];
        }

        var bands = new List<List<TextSpan>>();
        foreach (var span in spans.OrderBy(item => item.Top).ThenBy(item => item.Left))
        {
            var placed = false;
            foreach (var band in bands)
            {
                var top = band.Min(item => item.Top);
                var bottom = band.Max(item => item.Bottom);
                var overlap = Math.Min(bottom, span.Bottom) - Math.Max(top, span.Top);
                var minHeight = Math.Max(1, Math.Min(bottom - top, span.Height));
                if (overlap >= minHeight * 0.5)
                {
                    band.Add(span);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                bands.Add([span]);
            }
        }

        return [.. bands
            .Select(band => band.OrderBy(item => item.Left).ToList())
            .Select(band => new TextLine(
                JoinWords(band),
                band.Min(item => item.Left),
                band.Min(item => item.Top),
                band.Max(item => item.Right),
                band.Max(item => item.Bottom)))
            .Where(line => line.Text.Length > 0)
            .OrderBy(line => line.Top)
            .ThenBy(line => line.Left)];
    }

    /// <summary>
    /// 片段拼接：中日韩字符之间不补空格（PDF 常逐字成词），其余按字符间距补空格。
    /// </summary>
    public static string JoinWords(IReadOnlyList<TextSpan> spans)
    {
        var builder = new StringBuilder();
        TextSpan? previous = null;
        foreach (var span in spans.OrderBy(item => item.Left))
        {
            if (previous is not null && previous.Text.Length > 0 && span.Text.Length > 0)
            {
                var gap = span.Left - previous.Right;
                if (gap > Math.Max(0.8, Math.Min(previous.Height, span.Height) * 0.15)
                    && !(IsCjk(previous.Text[^1]) && IsCjk(span.Text[0])))
                {
                    builder.Append(' ');
                }
            }
            builder.Append(span.Text);
            previous = span;
        }
        return builder.ToString().Trim();
    }

    private static bool IsCjk(char value)
        => value is >= '\u2E80' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFFEF';
}
