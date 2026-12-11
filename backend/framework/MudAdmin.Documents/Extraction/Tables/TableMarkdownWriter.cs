using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 网格 + 文字 → Markdown 表格（FR-A2）：首行（或检出的表头行）作表头并补分隔行；
/// 合并单元格只在起点输出文本，其余位留空。全表无文字时返回 null，调用方退回纯文本。
/// </summary>
internal static class TableMarkdownWriter
{
    public static string? Write(DocumentLayoutTable grid, IReadOnlyList<TextSpan> words)
    {
        if (!TableGridText.TryResolve(grid, words, out var headerRow, out var cells, out _))
        {
            return null;
        }

        var builder = new StringBuilder();
        builder.Append('|');
        for (var column = 0; column < grid.ColumnCount; column++)
        {
            builder.Append(' ').Append(Escape(CellAt(cells, headerRow, column))).Append(" |");
        }
        builder.Append('\n').Append('|');
        for (var column = 0; column < grid.ColumnCount; column++)
        {
            builder.Append(" --- |");
        }
        for (var row = 0; row < grid.RowCount; row++)
        {
            if (row == headerRow)
            {
                continue;
            }
            var cellsInRow = Enumerable.Range(0, grid.ColumnCount)
                .Select(column => Escape(CellAt(cells, row, column))).ToList();
            if (cellsInRow.All(cell => cell.Length == 0))
            {
                continue;
            }
            builder.Append('\n').Append('|');
            foreach (var cell in cellsInRow)
            {
                builder.Append(' ').Append(cell).Append(" |");
            }
        }
        return builder.ToString();
    }

    private static string CellAt(string?[,] cells, int row, int column)
        => cells[row, column] ?? string.Empty;

    private static string Escape(string text)
        => text.Replace("|", "\\|").Replace('\r', ' ').Replace('\n', ' ').Trim();
}
