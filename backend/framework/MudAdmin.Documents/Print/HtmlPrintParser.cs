using System.Net;
using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Print;

/// <summary>
/// HTML 打印子集解析：只识别 h1~h6 / p / li / table / br 与纯文本块；
/// 其余标签一律剥离，脚本/样式整段丢弃，不加载任何外部资源。
/// </summary>
internal static partial class HtmlPrintParser
{
    public static IReadOnlyList<object> Parse(string html, IReadOnlyDictionary<string, string> values)
    {
        var cleaned = ScriptStylePattern().Replace(html, string.Empty);
        var blocks = new List<object>();

        foreach (Match match in BlockPattern().Matches(cleaned))
        {
            var tag = match.Groups["tag"].Value.ToLowerInvariant();
            var inner = match.Groups["inner"].Value;
            switch (tag)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                {
                    var level = tag[1] - '0';
                    var text = ToPlainText(inner);
                    if (text.Length > 0)
                    {
                        blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(text, values), level,
                            HasBold(inner), HasCenter(inner)));
                    }
                    break;
                }
                case "p" or "li" or "div":
                {
                    var text = ToPlainText(inner);
                    if (text.Length > 0)
                    {
                        blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(text, values), 0,
                            HasBold(inner), HasCenter(inner)));
                    }
                    break;
                }
                case "table":
                {
                    var table = ParseTable(inner, values);
                    if (table is not null)
                    {
                        blocks.Add(table);
                    }
                    break;
                }
            }
        }

        if (blocks.Count == 0)
        {
            // 没有块级标签：按 br 分段输出纯文本
            var text = ToPlainText(cleaned);
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                blocks.Add(new HtmlParagraphBlock(ReplacePlaceholders(line, values), 0, false, false));
            }
        }

        return blocks;
    }

    private static HtmlTableBlock? ParseTable(string inner, IReadOnlyDictionary<string, string> values)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (Match rowMatch in RowPattern().Matches(inner))
        {
            var cells = new List<string>();
            foreach (Match cellMatch in CellPattern().Matches(rowMatch.Groups["inner"].Value))
            {
                cells.Add(ReplacePlaceholders(ToPlainText(cellMatch.Groups["inner"].Value), values));
            }
            if (cells.Count > 0)
            {
                rows.Add(cells);
            }
        }
        return rows.Count > 0 ? new HtmlTableBlock(rows) : null;
    }

    /// <summary>剥离标签并转义实体；br 转换行</summary>
    public static string ToPlainText(string html)
    {
        var text = BrPattern().Replace(html, "\n");
        text = TagPattern().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        return string.Join('\n', text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    private static bool HasBold(string html) => BoldPattern().IsMatch(html);

    private static bool HasCenter(string html) => CenterPattern().IsMatch(html);

    private static string ReplacePlaceholders(string text, IReadOnlyDictionary<string, string> values)
        => PlaceholderPattern().Replace(text, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);

    [GeneratedRegex(@"<(script|style)[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ScriptStylePattern();

    [GeneratedRegex(@"(?<tag>h[1-6]|p|li|div|table)\b[^>]*>(?<inner>[\s\S]*?)</\k<tag>>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"<tr[^>]*>(?<inner>[\s\S]*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RowPattern();

    [GeneratedRegex(@"<t[dh]\b[^>]*>(?<inner>[\s\S]*?)</t[dh]>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CellPattern();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BrPattern();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"<(b|strong)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"text-align\s*:\s*center", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CenterPattern();

    [GeneratedRegex(@"\$\{([A-Za-z0-9_.\[\]]{1,128})\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderPattern();
}
