using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 区域阅读顺序（FR-A1）：递归 XY-cut —— 先找竖向分栏沟（整列优先），再找横向分栏沟（先上后下），
/// 无可用沟时退化为“行分组 + 行内从左到右”。只决定次序，不丢弃任何区域。
/// </summary>
internal static class PdfReadingOrder
{
    private const int MaxDepth = 16;
    private const double MinColumnGutter = 4;
    private const double MinRowGutter = 1;

    /// <summary>返回按阅读顺序排列的区域下标；输入为空时返回空。</summary>
    public static IReadOnlyList<int> Order(IReadOnlyList<DocumentLayoutRegion> regions)
    {
        if (regions.Count <= 1)
        {
            return Enumerable.Range(0, regions.Count).ToArray();
        }
        var indices = Enumerable.Range(0, regions.Count).ToList();
        var unionWidth = regions.Max(region => region.Right) - regions.Min(region => region.Left);
        var gutter = Math.Max(MinColumnGutter, unionWidth * 0.01);
        return Sort(regions, indices, gutter, 0);
    }

    private static List<int> Sort(IReadOnlyList<DocumentLayoutRegion> regions, List<int> indices,
        double gutter, int depth)
    {
        if (indices.Count <= 1 || depth >= MaxDepth)
        {
            return RowOrder(regions, indices);
        }

        if (FindCut(regions, indices, horizontal: false, gutter) is { } columns)
        {
            return [.. Sort(regions, columns.Left, gutter, depth + 1),
                .. Sort(regions, columns.Right, gutter, depth + 1)];
        }
        if (FindCut(regions, indices, horizontal: true, MinRowGutter) is { } rows)
        {
            return [.. Sort(regions, rows.Left, gutter, depth + 1),
                .. Sort(regions, rows.Right, gutter, depth + 1)];
        }
        return RowOrder(regions, indices);
    }

    /// <summary>
    /// 在指定轴向上找一条“无区域跨越”的沟：竖切取最大列间距，横切取最大行间距。
    /// 返回切分后的前后两组（保持原下标）。
    /// </summary>
    private static (List<int> Left, List<int> Right)? FindCut(IReadOnlyList<DocumentLayoutRegion> regions,
        List<int> indices, bool horizontal, double minGap)
    {
        var ordered = indices
            .OrderBy(index => horizontal ? regions[index].Top : regions[index].Left)
            .ThenBy(index => horizontal ? regions[index].Left : regions[index].Top)
            .ToList();

        var bestGap = minGap;
        var bestCount = 0;
        var edge = horizontal ? regions[ordered[0]].Bottom : regions[ordered[0]].Right;
        for (var i = 1; i < ordered.Count; i++)
        {
            var region = regions[ordered[i]];
            var start = horizontal ? region.Top : region.Left;
            var gap = start - edge;
            if (gap >= bestGap)
            {
                bestGap = gap;
                bestCount = i;
            }
            edge = Math.Max(edge, horizontal ? region.Bottom : region.Right);
        }

        if (bestCount == 0)
        {
            return null;
        }
        return (ordered[..bestCount], ordered[bestCount..]);
    }

    /// <summary>行分组：竖向重叠 ≥ 较矮者一半视为同一行；行按 top、行内按 left 排序。</summary>
    private static List<int> RowOrder(IReadOnlyList<DocumentLayoutRegion> regions, List<int> indices)
    {
        var rows = new List<List<int>>();
        foreach (var index in indices.OrderBy(index => regions[index].Top))
        {
            var region = regions[index];
            var placed = false;
            for (var row = 0; row < rows.Count; row++)
            {
                var last = regions[rows[row][0]];
                var overlap = Math.Min(last.Bottom, region.Bottom) - Math.Max(last.Top, region.Top);
                var minHeight = Math.Max(1, Math.Min(last.Bottom - last.Top, region.Bottom - region.Top));
                if (overlap >= minHeight * 0.5)
                {
                    rows[row].Add(index);
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                rows.Add([index]);
            }
        }

        var orderedRows = rows
            .Select(row => row.OrderBy(index => regions[index].Left).ToList())
            .ToList();
        return [.. orderedRows.SelectMany(row => row)];
    }
}
