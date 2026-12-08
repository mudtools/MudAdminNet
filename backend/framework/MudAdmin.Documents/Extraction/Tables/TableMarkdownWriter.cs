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
    public static string? Write(PdfTableGrid grid, IReadOnlyList<PdfTextWord> words)
    {
        if (grid.RowCount <= 0 || grid.ColumnCount <= 0 || grid.Cells.Count == 0)
        {
            return null;
        }

        var owners = new PdfTableCell?[grid.RowCount, grid.ColumnCount];
        foreach (var cell in grid.Cells)
        {
            for (var row = cell.Row; row < Math.Min(cell.Row + cell.RowSpan, grid.RowCount); row++)
            {
                for (var column = cell.Column; column < Math.Min(cell.Column + cell.ColumnSpan, grid.ColumnCount); column++)
                {
                    owners[row, column] = cell;
                }
            }
        }

        var texts = new Dictionary<(int Row, int Column), string>();
        foreach (var cell in grid.Cells)
        {
            var inside = words
                .Where(word => word.CenterX >= cell.Left && word.CenterX <= cell.Right
                               && word.CenterY >= cell.Top && word.CenterY <= cell.Bottom)
                .OrderBy(word => word.Top)
                .ThenBy(word => word.Left)
                .ToList();
            if (inside.Count == 0)
            {
                continue;
            }
            var text = string.Join(' ', PdfTextLines.GroupLines(inside).Select(line => line.Text));
            if (text.Length > 0)
            {
                texts[(cell.Row, cell.Column)] = Escape(text);
            }
        }

        if (texts.Count == 0)
        {
            return null;
        }

        var headerRow = ResolveHeaderRow(grid, texts);
        if (headerRow < 0)
        {
            headerRow = texts.Keys.Min(key => key.Row);
        }

        string CellAt(int row, int column)
        {
            var owner = owners[row, column];
            return owner is not null && owner.Row == row && owner.Column == column
                   && texts.TryGetValue((row, column), out var text)
                ? text
                : string.Empty;
        }

        var builder = new StringBuilder();
        builder.Append('|');
        for (var column = 0; column < grid.ColumnCount; column++)
        {
            builder.Append(' ').Append(CellAt(headerRow, column)).Append(" |");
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
            var cells = Enumerable.Range(0, grid.ColumnCount).Select(column => CellAt(row, column)).ToList();
            if (cells.All(cell => cell.Length == 0))
            {
                continue;
            }
            builder.Append('\n').Append('|');
            foreach (var cell in cells)
            {
                builder.Append(' ').Append(cell).Append(" |");
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// 表头行：优先取带文字的表头带；tsr 若把表头带多检出一行空白（常见），跳过该空行；
    /// 无表头文字时退回第一个有文字的行走表头，避免输出全空表头。
    /// </summary>
    private static int ResolveHeaderRow(PdfTableGrid grid, Dictionary<(int Row, int Column), string> texts)
    {
        var candidates = grid.Cells.Where(cell => cell.IsHeader)
            .Select(cell => cell.Row)
            .Distinct()
            .OrderBy(row => row)
            .ToList();
        var withText = candidates.FirstOrDefault(row => texts.Keys.Any(key => key.Row == row), -1);
        return withText;
    }

    private static string Escape(string text)
        => text.Replace("|", "\\|").Replace('\r', ' ').Replace('\n', ' ').Trim();
}
