using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// tsr 检测框 → 行列网格（FR-A2）。结构化类别（列/行/列标题/投影行标题/合并单元格/网格单元格）
/// 的边界先聚类成行带与列带，再把单元格框映射到网格；缺失的单元格按行带×列带补全，
/// 保证表格文本有落点。结构不足或规模异常时返回 null，由调用方退回纯文本行拼接。
/// </summary>
internal static class TableGridBuilder
{
    private const int ColumnClass = 1;
    private const int RowClass = 2;
    private const int ColumnHeaderClass = 3;
    private const int ProjectedRowHeaderClass = 4;
    private const int SpanningCellClass = 5;
    private const int GridCellClass = 6;
    private const int MaxRows = 200;
    private const int MaxColumns = 50;
    private const int MaxCells = 4000;

    public static PdfTableGrid? Build(int page, IReadOnlyList<YoloBox> boxes,
        double left, double top, double right, double bottom)
    {
        if (right - left < 4 || bottom - top < 4)
        {
            return null;
        }

        var columnEdges = new List<double> { left, right };
        columnEdges.AddRange(boxes.Where(box => box.ClassId == ColumnClass)
            .SelectMany(box => new[] { (double)box.Left, (double)box.Right }));
        if (columnEdges.Count == 2)
        {
            columnEdges.AddRange(boxes
                .Where(box => box.ClassId is GridCellClass or ColumnHeaderClass or SpanningCellClass)
                .SelectMany(box => new[] { (double)box.Left, (double)box.Right }));
        }
        var columns = Bands(columnEdges, left, right, MaxColumns);
        columns = columns is null ? null : PruneNarrow(columns, Math.Max(2, (right - left) * 0.02));
        if (columns is null)
        {
            return null;
        }

        var rowEdges = new List<double> { top, bottom };
        rowEdges.AddRange(boxes.Where(box => box.ClassId is RowClass or ProjectedRowHeaderClass or ColumnHeaderClass)
            .SelectMany(box => new[] { (double)box.Top, (double)box.Bottom }));
        if (rowEdges.Count == 2)
        {
            rowEdges.AddRange(boxes
                .Where(box => box.ClassId is GridCellClass or SpanningCellClass)
                .SelectMany(box => new[] { (double)box.Top, (double)box.Bottom }));
        }
        var rows = Bands(rowEdges, top, bottom, MaxRows);
        if (rows is null)
        {
            return null;
        }

        var rowCount = rows.Count - 1;
        var columnCount = columns.Count - 1;
        if (rowCount * columnCount > MaxCells)
        {
            return null;
        }

        var headerRows = boxes
            .Where(box => box.ClassId is ProjectedRowHeaderClass or ColumnHeaderClass)
            .Select(box => BandIndex(rows, (box.Top + box.Bottom) / 2))
            .Where(index => index >= 0)
            .ToHashSet();

        var cells = new Dictionary<(int Row, int Column), PdfTableCell>();
        var owned = new bool[rowCount, columnCount];
        foreach (var box in boxes
                     .Where(box => box.ClassId is ColumnHeaderClass or SpanningCellClass or GridCellClass)
                     .OrderByDescending(box => box.Area))
        {
            var row = BandIndex(rows, (box.Top + box.Bottom) / 2);
            var column = BandIndex(columns, (box.Left + box.Right) / 2);
            if (row < 0 || column < 0 || owned[row, column])
            {
                continue;
            }
            var endRow = Math.Max(row, BandIndex(rows, box.Bottom - 0.5));
            var endColumn = Math.Max(column, BandIndex(columns, box.Right - 0.5));
            var cell = new PdfTableCell(row, column,
                Math.Min(endRow, rowCount - 1) - row + 1,
                Math.Min(endColumn, columnCount - 1) - column + 1,
                box.ClassId == ColumnHeaderClass || headerRows.Contains(row),
                Math.Max(box.Left, left), Math.Max(box.Top, top),
                Math.Min(box.Right, right), Math.Min(box.Bottom, bottom));
            cells[(row, column)] = cell;
            for (var r = cell.Row; r < Math.Min(cell.Row + cell.RowSpan, rowCount); r++)
            {
                for (var c = cell.Column; c < Math.Min(cell.Column + cell.ColumnSpan, columnCount); c++)
                {
                    owned[r, c] = true;
                }
            }
        }

        // 补全未被任何单元格覆盖的网格位，让文字总能落到单元格
        for (var r = 0; r < rowCount; r++)
        {
            for (var c = 0; c < columnCount; c++)
            {
                if (owned[r, c])
                {
                    continue;
                }
                cells[(r, c)] = new PdfTableCell(r, c, 1, 1, headerRows.Contains(r),
                    columns[c], rows[r], columns[c + 1], rows[r + 1]);
            }
        }

        return new PdfTableGrid(page, left, top, right, bottom, rowCount, columnCount,
            [.. cells.Values.OrderBy(cell => cell.Row).ThenBy(cell => cell.Column)]);
    }

    /// <summary>边界去重（容差 = 表幅 1%）后形成升序带边界；规模异常返回 null。</summary>
    private static List<double>? Bands(List<double> edges, double min, double max, int maxBands)
    {
        var tolerance = Math.Max(1, (max - min) * 0.01);
        var sorted = edges.Select(edge => Math.Clamp(edge, min, max)).OrderBy(edge => edge).ToList();
        var bands = new List<double>(sorted.Count);
        foreach (var edge in sorted)
        {
            if (bands.Count == 0 || edge - bands[^1] > tolerance)
            {
                bands.Add(edge);
            }
        }
        if (bands.Count < 2 || bands.Count - 1 > maxBands)
        {
            return null;
        }
        return bands;
    }

    /// <summary>剔除宽度小于 <paramref name="minWidth"/> 的窄带（tsr 边缘毛刺），并入相邻带。</summary>
    private static List<double>? PruneNarrow(List<double> boundaries, double minWidth)
    {
        var pruned = new List<double> { boundaries[0] };
        for (var index = 1; index < boundaries.Count; index++)
        {
            if (boundaries[index] - pruned[^1] >= minWidth)
            {
                pruned.Add(boundaries[index]);
            }
        }
        // 末带过窄时用表右边收口，避免整列丢失
        if (pruned.Count < 2)
        {
            return null;
        }
        if (boundaries[^1] - pruned[^1] < minWidth)
        {
            pruned[^1] = boundaries[^1];
        }
        return pruned;
    }

    /// <summary>值所在带的起始下标；落在带外返回 -1。</summary>
    private static int BandIndex(List<double> boundaries, double value)
    {
        for (var index = boundaries.Count - 1; index >= 0; index--)
        {
            if (value >= boundaries[index] - 0.01)
            {
                return index >= boundaries.Count - 1 ? boundaries.Count - 2 : index;
            }
        }
        return -1;
    }
}
