using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>栏缝定位：按区域水平覆盖区间的空白带识别栏界中点，宽度门槛按页宽比例判定。</summary>
internal static class ColumnGutterLocator
{
    private const double MinGutterRatio = 0.02d;

    /// <summary>水平覆盖空隙中点：两个已覆盖区间之间、宽度至少 2% 页宽的空白带。</summary>
    public static List<double> Find(IEnumerable<DocumentLayoutRegion> candidates, double pageWidth)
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
