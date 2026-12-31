namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 一维栏心聚类：以栏缝中点为初始质心，对区域水平中心做 KMeans 细化，避免固定中缝误判边界行。
/// <para>迭代上限内收敛即返回按升序排列的质心；空簇保留原质心，调用方需自行校验可用质心数。</para>
/// </summary>
internal static class ColumnCenterClusterer
{
    private const int MaxIterations = 16;

    public static double[] Refine(IReadOnlyList<double> centers, IReadOnlyList<double> initialCentroids)
    {
        if (centers.Count == 0 || initialCentroids.Count == 0)
        {
            return [];
        }

        var centroids = initialCentroids.ToArray();
        var assignments = new int[centers.Count];
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var changed = false;
            var sums = new double[centroids.Length];
            var counts = new int[centroids.Length];
            for (var index = 0; index < centers.Count; index++)
            {
                var cluster = Nearest(centroids, centers[index]);
                if (assignments[index] != cluster)
                {
                    assignments[index] = cluster;
                    changed = true;
                }

                sums[cluster] += centers[index];
                counts[cluster]++;
            }

            for (var cluster = 0; cluster < centroids.Length; cluster++)
            {
                if (counts[cluster] > 0)
                {
                    centroids[cluster] = sums[cluster] / counts[cluster];
                }
            }

            if (!changed)
            {
                break;
            }
        }

        Array.Sort(centroids);
        return centroids;
    }

    internal static int Nearest(IReadOnlyList<double> centroids, double value)
    {
        var best = 0;
        var bestDistance = Math.Abs(value - centroids[0]);
        for (var index = 1; index < centroids.Count; index++)
        {
            var distance = Math.Abs(value - centroids[index]);
            if (distance < bestDistance)
            {
                best = index;
                bestDistance = distance;
            }
        }

        return best;
    }
}
