using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 栏归属分配：按区域包围盒在水平方向的覆盖空隙识别栏缝，给正文/图表区域标记从左到右栏号。
/// <para>
/// 通栏（宽度超过页宽 75%）保持 <c>ColumnIndex=0</c>，作为阅读流分段边界；切分出任一过窄列或找不到稳定栏缝时降级单栏。
/// </para>
/// </summary>
internal static class ColumnAssigner
{
    private const double FullWidthRatio = 0.75d;
    private const double MinGutterRatio = 0.02d;
    private const double MinColumnWidthRatio = 0.18d;
    private const int MaxColumns = 3;

    public static List<DocumentLayoutRegion> Assign(IReadOnlyList<DocumentLayoutRegion> regions,
        double pageWidth)
    {
        var result = regions.ToList();
        if (regions.Count <= 1 || pageWidth <= 0)
        {
            return result;
        }

        var candidates = new List<int>();
        for (var index = 0; index < result.Count; index++)
        {
            var width = result[index].Right - result[index].Left;
            // 通栏与零宽区域不参与栏缝识别，保持 ColumnIndex=0 作为阅读流分段边界
            if (width > pageWidth * FullWidthRatio || width <= 0)
            {
                continue;
            }

            candidates.Add(index);
        }

        if (candidates.Count < 2)
        {
            return result;
        }

        var gutters = FindGutters(candidates.Select(index => result[index]), pageWidth);
        if (gutters.Count == 0)
        {
            return result;
        }

        var columnCount = Math.Min(MaxColumns, gutters.Count + 1);
        var splits = gutters.Take(columnCount - 1).OrderBy(value => value).ToArray();
        // 栏缝切出过窄列说明空隙是正文内部留白而非栏界，降级单栏避免错位归属
        if (ColumnWidths(splits, pageWidth).Any(width => width < pageWidth * MinColumnWidthRatio))
        {
            return result;
        }
        var centers = candidates.Select(index => result[index].CenterX).ToArray();
        var centroids = ColumnCenterClusterer.Refine(centers, InitialCentroids(splits, pageWidth));
        var refined = IsValidCentroids(centroids, columnCount);

        foreach (var index in candidates)
        {
            var column = refined
                ? ColumnCenterClusterer.Nearest(centroids, result[index].CenterX) + 1
                : SplitColumn(result[index].CenterX, splits);
            result[index] = result[index] with { ColumnIndex = column };
        }

        return result;
    }

    /// <summary>按栏缝切分得到各列宽度（首列自页左缘起、末列至页右缘止）。</summary>
    private static double[] ColumnWidths(double[] splits, double pageWidth)
    {
        var widths = new double[splits.Length + 1];
        for (var index = 0; index < widths.Length; index++)
        {
            var left = index == 0 ? 0d : splits[index - 1];
            var right = index == splits.Length ? pageWidth : splits[index];
            widths[index] = right - left;
        }

        return widths;
    }

    private static double[] InitialCentroids(double[] splits, double pageWidth)
    {
        var centroids = new double[splits.Length + 1];
        for (var index = 0; index < centroids.Length; index++)
        {
            var left = index == 0 ? 0d : splits[index - 1];
            var right = index == splits.Length ? pageWidth : splits[index];
            centroids[index] = (left + right) / 2d;
        }

        return centroids;
    }

    private static bool IsValidCentroids(double[] centroids, int expected)
        => centroids.Length == expected && !centroids.Where((value, index)
            => index > 0 && value <= centroids[index - 1]).Any();

    private static int SplitColumn(double centerX, double[] splits)
    {
        var column = 1;
        while (column <= splits.Length && centerX > splits[column - 1])
        {
            column++;
        }

        return column;
    }

    /// <summary>水平覆盖空隙中点：两个已覆盖区间之间、宽度至少 2% 页宽的空白带。</summary>
    private static List<double> FindGutters(IEnumerable<DocumentLayoutRegion> candidates, double pageWidth)
    {
        var intervals = candidates
            .Select(region => (Start: Math.Max(0d, region.Left), End: Math.Min(pageWidth, region.Right)))
            .Where(interval => interval.End > interval.Start)
            .OrderBy(interval => interval.Start)
            .ThenBy(interval => interval.End)
            .ToArray();
        if (intervals.Length == 0)
        {
            return [];
        }

        var covered = new List<(double Start, double End)>();
        var start = intervals[0].Start;
        var end = intervals[0].End;
        for (var index = 1; index < intervals.Length; index++)
        {
            var (currentStart, currentEnd) = intervals[index];
            if (currentStart <= end)
            {
                end = Math.Max(end, currentEnd);
                continue;
            }

            covered.Add((start, end));
            start = currentStart;
            end = currentEnd;
        }

        covered.Add((start, end));

        var gutters = new List<double>();
        for (var index = 1; index < covered.Count; index++)
        {
            var gap = covered[index].Start - covered[index - 1].End;
            if (gap >= pageWidth * MinGutterRatio)
            {
                gutters.Add((covered[index].Start + covered[index - 1].End) / 2d);
            }
        }

        return gutters;
    }
}
