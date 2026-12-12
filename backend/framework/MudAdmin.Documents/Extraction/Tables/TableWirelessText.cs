using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 无线表回退（docs/需求说明-06-AI知识库.md §4.5）：结构缺失/退化且分类为 <see cref="DocumentTableKind.Wireless"/> 时，
/// 按 OCR 行纵向重叠分簇成行、按列间空白切分成列，生成文本网格；<c>Html</c> 置 null（不伪造 HTML）。
/// 聚类失败（无框内文字）返回 <c>null</c>，由调用方退回区域文本。
/// </summary>
internal static class TableWirelessText
{
    private const int MaxRows = 200;
    private const int MaxColumns = 100;

    public static string? Build(DocumentLayoutTable table, IReadOnlyList<TextSpan> spans)
    {
        var inside = spans
            .Where(span => span.CenterX >= table.Left && span.CenterX <= table.Right
                           && span.CenterY >= table.Top && span.CenterY <= table.Bottom)
            .Where(span => span.Text.Trim().Length > 0)
            .ToList();
        if (inside.Count == 0)
        {
            return null;
        }

        var rows = GroupRows(inside);
        if (rows.Count == 0 || rows.Count > MaxRows)
        {
            return null;
        }

        var grid = new Dictionary<(int Row, int Column), StringBuilder>();
        var columnCount = 0;
        for (var row = 0; row < rows.Count; row++)
        {
            var columns = SplitColumns(rows[row], table);
            if (columns.Count == 0 || columns.Count > MaxColumns)
            {
                continue;
            }
            columnCount = Math.Max(columnCount, columns.Count);
            foreach (var (column, text) in columns)
            {
                if (text.Length == 0)
                {
                    continue;
                }
                var key = (row, column);
                if (!grid.TryGetValue(key, out var builder))
                {
                    builder = new StringBuilder();
                    grid[key] = builder;
                }
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }
                builder.Append(text);
            }
        }
        if (columnCount == 0 || grid.Count == 0)
        {
            return null;
        }

        var result = new StringBuilder();
        for (var row = 0; row < rows.Count; row++)
        {
            var parts = new List<string>(columnCount);
            for (var column = 0; column < columnCount; column++)
            {
                if (grid.TryGetValue((row, column), out var builder) && builder.Length > 0)
                {
                    parts.Add(builder.ToString());
                }
            }
            if (parts.Count == 0)
            {
                continue;
            }
            if (result.Length > 0)
            {
                result.Append('\n');
            }
            result.Append(string.Join('\t', parts));
        }
        return result.Length == 0 ? null : result.ToString();
    }

    /// <summary>纵向重叠分簇：中心线偏差不超过行高的一半即视为同一视觉行。</summary>
    private static List<List<TextSpan>> GroupRows(List<TextSpan> spans)
    {
        var ordered = spans.OrderBy(span => span.CenterY).ThenBy(span => span.Top).ToList();
        var rows = new List<List<TextSpan>>();
        foreach (var span in ordered)
        {
            var height = Math.Max(span.Height, 1);
            var current = rows.LastOrDefault();
            if (current is null || Math.Abs(span.CenterY - current[0].CenterY) > height * 0.75)
            {
                rows.Add([span]);
            }
            else
            {
                current.Add(span);
            }
        }
        return rows;
    }

    /// <summary>行内切列：相邻片段间隙超过阈值（页面宽 1% 或字高 0.8 倍，取大者）即分段。</summary>
    private static List<(int Column, string Text)> SplitColumns(List<TextSpan> rowSpans, DocumentLayoutTable table)
    {
        var ordered = rowSpans.OrderBy(span => span.Left).ThenBy(span => span.Top).ToList();
        var threshold = Math.Max((table.Right - table.Left) * 0.01, ordered[0].Height * 0.8);
        var columns = new List<(int Column, string Text)>();
        var builder = new StringBuilder();
        var rightEdge = double.NegativeInfinity;
        var column = 0;
        foreach (var span in ordered)
        {
            if (builder.Length > 0 && span.Left - rightEdge > threshold)
            {
                columns.Add((column++, builder.ToString().Trim()));
                builder.Clear();
            }
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }
            builder.Append(span.Text.Trim());
            rightEdge = Math.Max(rightEdge, span.Right);
        }
        if (builder.Length > 0)
        {
            columns.Add((column, builder.ToString().Trim()));
        }
        return columns;
    }
}
