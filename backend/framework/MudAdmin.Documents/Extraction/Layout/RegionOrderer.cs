using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 区域阅读顺序（docs/需求说明-06-AI知识库.md）：模型 <c>Order</c> 作主脊，无 <c>Order</c> 的区域按栏内锚点插入，
/// 整页无 <c>Order</c> 时按栏流回退 <see cref="PdfReadingOrder"/>（XY-cut）。
/// <para>
/// 为什么需要主脊：PP-DocLayoutV4 只给“有阅读顺序语义”的标签（标题/正文/公式/竖排/参考文献）排序号，
/// 表格、图片、图注没有 <c>Order</c>；纯启发式排序会把表格塞到页首或跨到下一栏。
/// </para>
/// <para>
/// <b>唯一排序入口</b>：新代码不得另写几何排序；<see cref="PdfReadingOrder"/> 只在“整页无 Order 且未识别出多栏”时被调用。
/// </para>
/// </summary>
internal static class RegionOrderer
{
    /// <summary>返回按阅读顺序排列的区域下标（不丢区域、不重排内容）。</summary>
    public static IReadOnlyList<int> Order(IReadOnlyList<DocumentLayoutRegion> regions)
    {
        if (regions.Count <= 1)
        {
            return Enumerable.Range(0, regions.Count).ToArray();
        }

        var hasColumns = regions.Any(region => region.ColumnIndex > 0);
        var spine = Enumerable.Range(0, regions.Count)
            .Where(index => regions[index].Order is not null)
            .OrderBy(index => regions[index].Order)
            .ThenBy(index => regions[index].Top)
            .ThenBy(index => regions[index].Left)
            .ToList();
        if (spine.Count == 0)
        {
            if (hasColumns)
            {
                return ColumnFlowOrder(regions);
            }

            // 模型降级/旧模型：整页回退 XY-cut，行为可预测
            return PdfReadingOrder.Order(regions);
        }

        // 无 Order 的区域：按主脊锚点确定落点；同一落点内按栏号分组，避免左右栏同高度内容交错。
        var buckets = new List<int>[spine.Count + 1];
        foreach (var index in Enumerable.Range(0, regions.Count).Where(index => regions[index].Order is null))
        {
            var insert = spine.Count(spineIndex => regions[spineIndex].Top < regions[index].Top);
            (buckets[insert] ??= []).Add(index);
        }

        var result = new List<int>(regions.Count);
        for (var slot = 0; slot <= spine.Count; slot++)
        {
            if (buckets[slot] is { Count: > 1 } group)
            {
                group.Sort((left, right) => CompareSameBucket(regions, left, right));
            }
            if (buckets[slot] is { } items)
            {
                result.AddRange(items);
            }
            if (slot < spine.Count)
            {
                result.Add(spine[slot]);
            }
        }
        return result;
    }

    /// <summary>同落点排序：单栏保持既有“先左后上”；多栏时先左栏后右栏，再按上到下、左到右。</summary>
    private static int CompareSameBucket(IReadOnlyList<DocumentLayoutRegion> regions, int left, int right)
    {
        if (regions.All(region => region.ColumnIndex == 0))
        {
            return regions[left].Left != regions[right].Left
                ? regions[left].Left.CompareTo(regions[right].Left)
                : regions[left].Top.CompareTo(regions[right].Top);
        }

        var leftRank = Math.Max(0, regions[left].ColumnIndex);
        var rightRank = Math.Max(0, regions[right].ColumnIndex);
        if (leftRank != rightRank)
        {
            return leftRank.CompareTo(rightRank);
        }

        if (regions[left].Top != regions[right].Top)
        {
            return regions[left].Top.CompareTo(regions[right].Top);
        }

        return regions[left].Left.CompareTo(regions[right].Left);
    }

    /// <summary>
    /// 无模型 Order 的栏流：通栏块按 Top 切分阅读段，段内从左到右逐栏输出；
    /// 避免 XY-cut 把左右栏同一水平行的文字合并交错。
    /// </summary>
    private static List<int> ColumnFlowOrder(IReadOnlyList<DocumentLayoutRegion> regions)
    {
        var result = new List<int>(regions.Count);
        var pending = new List<int>();
        foreach (var index in regions.Select((region, index) => (region, index))
                     .OrderBy(item => item.region.Top)
                     .ThenBy(item => item.region.Left)
                     .Select(item => item.index))
        {
            if (regions[index].ColumnIndex != 0)
            {
                pending.Add(index);
                continue;
            }

            FlushPending(regions, pending, result);
            result.Add(index);
        }

        FlushPending(regions, pending, result);
        return result;
    }

    private static void FlushPending(IReadOnlyList<DocumentLayoutRegion> regions, List<int> pending,
        List<int> result)
    {
        if (pending.Count == 0)
        {
            return;
        }

        result.AddRange(pending
            .OrderBy(index => regions[index].ColumnIndex)
            .ThenBy(index => regions[index].Top)
            .ThenBy(index => regions[index].Left));
        pending.Clear();
    }
}
