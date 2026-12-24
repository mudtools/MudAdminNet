namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 文字片段聚行并保留行置信度：按竖向重叠聚带，行内按左缘排序拼接，置信度按字符数加权。
/// </summary>
internal static class PdfScoredTextLines
{
    /// <summary>
    /// 聚行并保留每行按字符数加权的平均置信度；纯文字层行（无分数）为 null。
    /// 供人工校对快照导出「行框 + 行文本 + 行置信度」使用。
    /// </summary>
    public static IReadOnlyList<(TextLine Line, double? Score)> GroupLinesDetailed(IReadOnlyList<TextSpan> spans)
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
            .Select(band => (
                Line: new TextLine(
                    PdfTextLines.JoinWords(band),
                    band.Min(item => item.Left),
                    band.Min(item => item.Top),
                    band.Max(item => item.Right),
                    band.Max(item => item.Bottom)),
                Score: WeightedScore(band)))
            .Where(item => item.Line.Text.Length > 0)
            .OrderBy(item => item.Line.Top)
            .ThenBy(item => item.Line.Left)];
    }

    /// <summary>行内片段按字符数加权平均置信度；全部无分数时返回 null。</summary>
    private static double? WeightedScore(List<TextSpan> band)
    {
        double sum = 0;
        var chars = 0;
        foreach (var span in band)
        {
            if (span.Score is not { } score)
            {
                continue;
            }
            var weight = Math.Max(1, span.Text.Length);
            sum += score * weight;
            chars += weight;
        }
        return chars == 0 ? null : sum / chars;
    }
}
