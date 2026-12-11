using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 网格 + 文字 → HTML 表格（FR-A2 / PRD-20 §4.3.4）：
/// <c>&lt;table&gt;[&lt;caption&gt;…&lt;/caption&gt;]&lt;tr&gt;&lt;td colspan rowspan&gt;…</c>。
/// 合并单元格只在起点输出 <c>&lt;td&gt;</c>，被覆盖位省略；全表无文字时返回 null。
/// </summary>
internal static class TableHtmlWriter
{
    public static string? Write(DocumentLayoutTable grid, IReadOnlyList<TextSpan> words, string? caption = null)
    {
        if (!TableGridText.TryResolve(grid, words, out var headerRow, out var cells, out var owners))
        {
            return null;
        }

        var builder = new StringBuilder();
        builder.Append("<table>");
        if (!string.IsNullOrWhiteSpace(caption))
        {
            builder.Append("<caption>").Append(Escape(caption.Trim())).Append("</caption>");
        }

        var emittedAnyRow = false;
        for (var row = 0; row < grid.RowCount; row++)
        {
            if (row != headerRow && !RowHasOriginText(grid, cells, owners, row))
            {
                continue;
            }
            var rowBuilder = new StringBuilder();
            for (var column = 0; column < grid.ColumnCount; column++)
            {
                if (!TryGetOrigin(grid, cells, owners, row, column, out var text, out var rowSpan, out var columnSpan))
                {
                    // 被合并格省略：由起点单元格的 colspan/rowspan 覆盖
                    continue;
                }
                rowBuilder.Append('<').Append("td");
                if (columnSpan > 1)
                {
                    rowBuilder.Append(" colspan=\"").Append(columnSpan).Append('"');
                }
                if (rowSpan > 1)
                {
                    rowBuilder.Append(" rowspan=\"").Append(rowSpan).Append('"');
                }
                rowBuilder.Append('>').Append(Escape(text)).Append("</td>");
            }
            if (rowBuilder.Length == 0)
            {
                continue;
            }
            builder.Append('\n').Append("<tr>").Append(rowBuilder).Append("</tr>");
            emittedAnyRow = true;
        }
        if (!emittedAnyRow)
        {
            return null;
        }
        builder.Append('\n').Append("</table>");
        return builder.ToString();
    }

    /// <summary>取合并单元格起点的文本与跨度；被覆盖位返回 false（调用方省略该格）。</summary>
    private static bool TryGetOrigin(DocumentLayoutTable grid, string?[,] cells, DocumentLayoutTableCell?[,] owners,
        int row, int column, out string text, out int rowSpan, out int columnSpan)
    {
        text = string.Empty;
        rowSpan = 1;
        columnSpan = 1;
        var owner = TableGridText.FindOwner(owners, grid, row, column);
        if (owner is null || owner.Row != row || owner.Column != column)
        {
            return false;
        }
        if (cells[row, column] is not { } value)
        {
            return false;
        }
        text = value;
        rowSpan = owner.RowSpan;
        columnSpan = owner.ColumnSpan;
        return true;
    }

    private static bool RowHasOriginText(DocumentLayoutTable grid, string?[,] cells, DocumentLayoutTableCell?[,] owners, int row)
    {
        for (var column = 0; column < grid.ColumnCount; column++)
        {
            if (TryGetOrigin(grid, cells, owners, row, column, out _, out _, out _))
            {
                return true;
            }
        }
        return false;
    }

    private static string Escape(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace('\r', ' ').Replace('\n', ' ').Trim();
}
