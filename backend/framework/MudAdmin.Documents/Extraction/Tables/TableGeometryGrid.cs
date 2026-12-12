using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>表格结构模型输出的单元格框（裁剪图像素，左上原点、y 向下）。</summary>
internal readonly record struct TableCellBox(int X1, int Y1, int X2, int Y2);

/// <summary>
/// 纯几何网格（docs/需求说明-06-AI知识库.md §4.5）：SLANet_plus 单元格框 → <see cref="DocumentLayoutTable"/> 的行列/跨度/页面 pt 包围盒。
/// <b>不做任何文字匹配</b>——单元格文本由 <see cref="TableOfficialRenderer"/> 统一走组件官方 <c>Merge</c>，
/// 避免出现第二套匹配语义。行列/单元格超限视为无效表格。
/// </summary>
internal static class TableGeometryGrid
{
    private const int MaxRows = 200;
    private const int MaxColumns = 50;
    private const int MaxCells = 4000;
    private const double RelativeClusterTolerance = 0.005;

    /// <summary>
    /// @param originLeft/@param originTop: 表格区域左上角页面 pt；
    /// @param scaleX/@param scaleY: 页面 pt / 裁剪图像素（Rectifier 重采样后可能各向不同）。
    /// </summary>
    public static DocumentLayoutTable? Build(int page, IReadOnlyList<TableCellBox> cells,
        double originLeft, double originTop, double scaleX, double scaleY, DocumentTableKind kind)
    {
        if (cells.Count == 0 || scaleX <= 0 || scaleY <= 0)
        {
            return null;
        }
        var width = cells.Max(cell => cell.X2) - cells.Min(cell => cell.X1);
        if (width <= 0)
        {
            return null;
        }

        var tolerance = Math.Max(2, width * RelativeClusterTolerance);
        var columnStarts = Cluster(cells.Select(cell => cell.X1), tolerance);
        var rowStarts = Cluster(cells.Select(cell => cell.Y1), tolerance);
        if (columnStarts.Count is 0 or > MaxColumns || rowStarts.Count is 0 or > MaxRows)
        {
            return null;
        }
        if ((long)columnStarts.Count * rowStarts.Count > MaxCells)
        {
            return null;
        }

        var byOrigin = new Dictionary<(int Row, int Column), DocumentLayoutTableCell>();
        foreach (var cell in cells)
        {
            var column = NearestIndex(columnStarts, cell.X1);
            var row = NearestIndex(rowStarts, cell.Y1);
            if (row < 0 || column < 0)
            {
                continue;
            }
            var columnSpan = Math.Clamp(
                1 + CountInside(columnStarts, cell.X1, cell.X2, tolerance), 1, columnStarts.Count - column);
            var rowSpan = Math.Clamp(
                1 + CountInside(rowStarts, cell.Y1, cell.Y2, tolerance), 1, rowStarts.Count - row);
            var mapped = new DocumentLayoutTableCell(row, column, rowSpan, columnSpan, row == 0,
                originLeft + cell.X1 * scaleX, originTop + cell.Y1 * scaleY,
                originLeft + cell.X2 * scaleX, originTop + cell.Y2 * scaleY);
            if (byOrigin.TryGetValue((row, column), out var existing) && Area(mapped) <= Area(existing))
            {
                continue;
            }
            byOrigin[(row, column)] = mapped;
        }
        if (byOrigin.Count == 0)
        {
            return null;
        }

        var kept = byOrigin.Values.OrderBy(cell => cell.Row).ThenBy(cell => cell.Column).ToList();
        var left = kept.Min(cell => cell.Left);
        var top = kept.Min(cell => cell.Top);
        var right = kept.Max(cell => cell.Right);
        var bottom = kept.Max(cell => cell.Bottom);
        if (right - left <= 0 || bottom - top <= 0)
        {
            return null;
        }
        return new DocumentLayoutTable(page, left, top, right, bottom,
            rowStarts.Count, columnStarts.Count, kind, kept);
    }

    /// <summary>一维聚类：相邻差不超过容差归为一组，组内取均值。</summary>
    private static List<int> Cluster(IEnumerable<int> values, double tolerance)
    {
        var centers = new List<double>();
        foreach (var value in values.Order())
        {
            if (centers.Count == 0 || value - centers[^1] > tolerance)
            {
                centers.Add(value);
            }
            else
            {
                centers[^1] = (centers[^1] + value) / 2;
            }
        }
        return centers.Select(center => (int)Math.Round(center)).ToList();
    }

    private static int NearestIndex(List<int> starts, int value)
    {
        var best = -1;
        var bestDistance = int.MaxValue;
        for (var index = 0; index < starts.Count; index++)
        {
            var distance = Math.Abs(starts[index] - value);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }
        }
        return best;
    }

    /// <summary>框内（不含两端容差带）的行/列起点数，用于推导跨度。</summary>
    private static int CountInside(List<int> starts, int begin, int end, double tolerance)
    {
        var margin = tolerance / 2;
        var count = 0;
        foreach (var start in starts)
        {
            if (start > begin + margin && start < end - margin)
            {
                count++;
            }
        }
        return count;
    }

    private static double Area(DocumentLayoutTableCell cell)
        => (cell.Right - cell.Left) * (cell.Bottom - cell.Top);
}
