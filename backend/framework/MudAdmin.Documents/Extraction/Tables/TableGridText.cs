using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 网格 + 文字 → 单元格文本（FR-A2，Markdown/HTML 两种输出的公共事实源）。
/// 合并单元格只在起点保留文字，其余被覆盖位为空；表头行优先取带文字的表头带，
/// 无表头文字时退回第一个有文字的行走表头。
/// </summary>
internal static class TableGridText
{
    public static bool TryResolve(DocumentLayoutTable grid, IReadOnlyList<TextSpan> words,
        out int headerRow, out string?[,] cells, out DocumentLayoutTableCell?[,] owners)
    {
        cells = new string?[grid.RowCount, grid.ColumnCount];
        owners = new DocumentLayoutTableCell?[grid.RowCount, grid.ColumnCount];
        if (grid.RowCount <= 0 || grid.ColumnCount <= 0 || grid.Cells.Count == 0)
        {
            headerRow = -1;
            return false;
        }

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
                cells[cell.Row, cell.Column] = text;
            }
        }

        var firstRowWithText = -1;
        for (var row = 0; row < grid.RowCount; row++)
        {
            if (RowHasText(cells, row))
            {
                firstRowWithText = row;
                break;
            }
        }
        if (firstRowWithText < 0)
        {
            headerRow = -1;
            return false;
        }

        headerRow = ResolveHeaderRow(grid, cells);
        if (headerRow < 0)
        {
            headerRow = firstRowWithText;
        }
        return true;
    }

    /// <summary>该格是否为合并单元格的起点且带文字（只有起点才输出内容）。</summary>
    public static bool IsOriginWithText(string?[,] cells, int row, int column, DocumentLayoutTable grid)
        => RowColumnInRange(grid, row, column) && cells[row, column] is not null;

    /// <summary>单元格起点（被合并格返回其起点单元格，未覆盖位返回 null）。</summary>
    public static DocumentLayoutTableCell? FindOwner(DocumentLayoutTableCell?[,] owners, DocumentLayoutTable grid, int row, int column)
        => RowColumnInRange(grid, row, column) ? owners[row, column] : null;

    private static bool RowColumnInRange(DocumentLayoutTable grid, int row, int column)
        => row >= 0 && row < grid.RowCount && column >= 0 && column < grid.ColumnCount;

    private static bool RowHasText(string?[,] cells, int row)
    {
        for (var column = 0; column < cells.GetLength(1); column++)
        {
            if (cells[row, column] is not null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 表头行：优先取带文字的表头带；tsr 若把表头带多检出一行空白（常见），跳过该空行；
    /// 无表头文字时返回 -1 由调用方退回第一个有文字的行。
    /// </summary>
    private static int ResolveHeaderRow(DocumentLayoutTable grid, string?[,] cells)
    {
        var candidates = grid.Cells.Where(cell => cell.IsHeader)
            .Select(cell => cell.Row)
            .Distinct()
            .OrderBy(row => row)
            .ToList();
        return candidates.FirstOrDefault(row => RowHasText(cells, row), -1);
    }
}
