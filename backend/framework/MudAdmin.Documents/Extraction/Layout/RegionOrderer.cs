using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 区域阅读顺序（docs/需求说明-06-AI知识库.md §5.2）：模型 <c>Order</c> 作主脊，无 <c>Order</c> 的区域按纵向锚点插入，
/// 整页无 <c>Order</c> 时回退 <see cref="PdfReadingOrder"/>（XY-cut）。
/// <para>
/// 为什么需要主脊：PP-DocLayoutV4 只给“有阅读顺序语义”的标签（标题/正文/公式/竖排/参考文献）排序号，
/// 表格、图片、图注没有 <c>Order</c>；纯启发式排序会把表格塞到页首或跨到下一栏。
/// </para>
/// <para>
/// <b>唯一排序入口</b>：新代码不得另写几何排序；<see cref="PdfReadingOrder"/> 只在“整页无 Order”时被调用。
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

        var spine = Enumerable.Range(0, regions.Count)
            .Where(index => regions[index].Order is not null)
            .OrderBy(index => regions[index].Order)
            .ThenBy(index => regions[index].Top)
            .ThenBy(index => regions[index].Left)
            .ToList();
        if (spine.Count == 0)
        {
            // 模型降级/旧模型：整页回退 XY-cut，行为可预测
            return PdfReadingOrder.Order(regions);
        }

        // 无 Order 的区域：按“主脊中 Top 小于本区域 Top 的数量”确定插入下标（0..spine.Count）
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
                // 同一落点内先左后上：双栏页的图/表跟随它所在栏
                group.Sort((left, right) => regions[left].Left != regions[right].Left
                    ? regions[left].Left.CompareTo(regions[right].Left)
                    : regions[left].Top.CompareTo(regions[right].Top));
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
}
