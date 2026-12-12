using System.Text;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 官方表格 HTML → 纯文本（docs/需求说明-06-AI知识库.md §4.5）：<c>Section.Text</c> 与 <c>Section.Html</c> 的单元格集合
/// 必须一致，因此 Text 由<b>同一份官方 Merge HTML</b> 渲染而来，不再维护第二套匹配逻辑。
/// <para>规则：行优先、行内制表符、行间换行、跳过空单元格、尊重 colspan/rowspan（合并格在覆盖位重复文本）。</para>
/// </summary>
internal static class TableHtmlText
{
    private const int MaxRows = 200;
    private const int MaxColumns = 100;

    public static string Render(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var rows = ParseRows(html);
        if (rows.Count == 0 || rows.Count > MaxRows)
        {
            return string.Empty;
        }

        // 网格化：先按行内 td 顺序落位（跳过被上方 rowspan 占用的列），再把文本复制到所有覆盖位
        var occupied = new Dictionary<(int Row, int Column), bool>();
        var grid = new Dictionary<(int Row, int Column), string>();
        var maxColumn = 0;
        for (var row = 0; row < rows.Count; row++)
        {
            var column = 0;
            foreach (var cell in rows[row])
            {
                while (occupied.ContainsKey((row, column)))
                {
                    column++;
                }
                var span = Math.Clamp(cell.ColumnSpan, 1, MaxColumns);
                var rowSpan = Math.Clamp(cell.RowSpan, 1, MaxRows);
                for (var r = row; r < Math.Min(row + rowSpan, rows.Count); r++)
                {
                    for (var c = column; c < column + span; c++)
                    {
                        occupied[(r, c)] = true;
                        grid[(r, c)] = cell.Text;
                    }
                }
                maxColumn = Math.Max(maxColumn, column + span);
                column += span;
            }
        }
        if (maxColumn is 0 or > MaxColumns)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (var row = 0; row < rows.Count; row++)
        {
            var parts = new List<string>();
            for (var column = 0; column < maxColumn; column++)
            {
                if (grid.TryGetValue((row, column), out var value) && !string.IsNullOrEmpty(value))
                {
                    parts.Add(value);
                }
            }
            if (parts.Count == 0)
            {
                continue;
            }
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }
            builder.Append(string.Join('\t', parts));
        }
        return builder.ToString();
    }

    /// <summary>轻量扫描：只取 tr/td/th 结构与文本，忽略 caption 等包裹标签。</summary>
    private static List<List<RawCell>> ParseRows(string html)
    {
        var rows = new List<List<RawCell>> { new() };
        var current = new StringBuilder();
        var inCell = false;
        var columnSpan = 1;
        var rowSpan = 1;
        var position = 0;
        while (position < html.Length)
        {
            var tagStart = html.IndexOf('<', position);
            if (tagStart < 0)
            {
                AppendText(current, html[position..], inCell);
                break;
            }
            AppendText(current, html[position..tagStart], inCell);

            var tagEnd = html.IndexOf('>', tagStart);
            if (tagEnd < 0)
            {
                break;
            }
            var tag = html.Substring(tagStart + 1, tagEnd - tagStart - 1).Trim();
            var name = TagName(tag);
            switch (name)
            {
                case "tr":
                    rows.Add([]);
                    inCell = false;
                    break;
                case "td" or "th":
                    inCell = true;
                    columnSpan = ParseSpan(tag, "colspan");
                    rowSpan = ParseSpan(tag, "rowspan");
                    current.Clear();
                    break;
                case "/td" or "/th":
                    if (inCell)
                    {
                        rows[^1].Add(new RawCell(current.ToString(), columnSpan, rowSpan));
                        inCell = false;
                    }
                    break;
            }
            position = tagEnd + 1;
        }

        return rows.Where(row => row.Count > 0).ToList();
    }

    private static void AppendText(StringBuilder builder, string text, bool inCell)
    {
        if (inCell && text.Length > 0)
        {
            builder.Append(Decode(text));
        }
    }

    /// <summary>标签名（小写，截断到空白/等号/引号前；保留闭合斜杠以便区分）。</summary>
    private static string TagName(string tag)
    {
        var builder = new StringBuilder(tag.Length);
        foreach (var character in tag)
        {
            if (char.IsWhiteSpace(character) || character == '=' || character == '"')
            {
                break;
            }
            builder.Append(char.ToLowerInvariant(character));
        }
        return builder.ToString();
    }

    private static int ParseSpan(string tag, string attribute)
    {
        var marker = tag.IndexOf(attribute, StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return 1;
        }
        var start = tag.IndexOf('=', marker);
        if (start < 0)
        {
            return 1;
        }
        start++;
        while (start < tag.Length && (tag[start] == '"' || char.IsWhiteSpace(tag[start])))
        {
            start++;
        }
        var end = start;
        while (end < tag.Length && char.IsDigit(tag[end]))
        {
            end++;
        }
        return end > start && int.TryParse(tag[start..end], out var value) ? Math.Clamp(value, 1, MaxColumns) : 1;
    }

    private static string Decode(string text) => text
        .Replace("&amp;", "&", StringComparison.Ordinal)
        .Replace("&lt;", "<", StringComparison.Ordinal)
        .Replace("&gt;", ">", StringComparison.Ordinal)
        .Replace("&quot;", "\"", StringComparison.Ordinal)
        .Replace("&#39;", "'", StringComparison.Ordinal)
        .Replace("&nbsp;", " ", StringComparison.Ordinal);

    private sealed record RawCell(string Text, int ColumnSpan, int RowSpan);
}
