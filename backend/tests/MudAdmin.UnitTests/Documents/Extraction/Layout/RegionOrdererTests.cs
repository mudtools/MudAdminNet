using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.UnitTests.Documents.Extraction.Layout;

/// <summary>
/// 区域阅读顺序（docs/需求说明-06-AI知识库.md §5.2）：模型 <c>Order</c> 作主脊、无 Order 区域按纵向锚点插入、
/// 整页无 Order 回退 XY-cut。锁定"表格/图片不会被排到页首或跨到下一栏"。
/// </summary>
public sealed class RegionOrdererTests
{
    [Fact]
    public void 单区域原序返回()
        => Assert.Equal([0], RegionOrderer.Order([Region("body", 0, 0, 10, 10)]));

    [Fact]
    public void 有Order时按Order升序排列()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region("text", 0, 100, 100, 200, order: 2),
            Region("doc_title", 0, 0, 100, 40, order: 1)
        };

        Assert.Equal([1, 0], RegionOrderer.Order(regions));
    }

    [Fact]
    public void 无Order区域应按纵向锚点插入主脊()
    {
        // 主脊：标题（Top 0）→ 正文（Top 200）；表格 Top 100 应插在两者之间
        var regions = new List<DocumentLayoutRegion>
        {
            Region("table", 0, 100, 100, 150),
            Region("text", 0, 200, 100, 400, order: 2),
            Region("doc_title", 0, 0, 100, 40, order: 1)
        };

        Assert.Equal([2, 0, 1], RegionOrderer.Order(regions));
    }

    [Fact]
    public void 同一落点内的区域应先左后上()
    {
        // 两个无 Order 区域都落在标题之后、正文之前：左栏在前
        var regions = new List<DocumentLayoutRegion>
        {
            Region("image", 320, 100, 600, 200),
            Region("image", 0, 120, 280, 220),
            Region("text", 0, 400, 600, 700, order: 2),
            Region("doc_title", 0, 0, 600, 40, order: 1)
        };

        Assert.Equal([3, 1, 0, 2], RegionOrderer.Order(regions));
    }

    [Fact]
    public void 整页无Order时回退XYcut且不丢区域()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region("plain text", 0, 200, 280, 400),
            Region("plain text", 0, 0, 600, 40),
            Region("plain text", 320, 200, 600, 400),
            Region("plain text", 0, 50, 280, 180)
        };

        var order = RegionOrderer.Order(regions);

        Assert.Equal(regions.Count, order.Count);
        Assert.Equal(regions.Count, order.Distinct().Count());
        Assert.Equal([1, 3, 0, 2], order);
    }

    [Fact]
    public void 尾部无Order区域应落在主脊之后()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region("text", 0, 100, 600, 200, order: 1),
            Region("footnote", 0, 800, 600, 830)
        };

        Assert.Equal([0, 1], RegionOrderer.Order(regions));
    }

    private static DocumentLayoutRegion Region(string label, double left, double top, double right, double bottom,
        int? order = null)
        => new(DocumentLayoutAnalyzer.MapLabel(label), label, 0.9, left, top, right, bottom, order);
}
