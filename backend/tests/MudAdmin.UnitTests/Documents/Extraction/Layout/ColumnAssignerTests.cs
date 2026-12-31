using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.UnitTests.Documents.Extraction.Layout;

/// <summary>栏归属识别与无主脊栏流顺序：双栏页不得把右栏内容插进左栏行间。</summary>
public sealed class ColumnAssignerTests
{
    private const double PageWidth = 600;

    [Fact]
    public void 双栏正文应分配从左到右栏号()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(10, 100, 280, 140),
            Region(320, 100, 590, 140),
            Region(10, 200, 280, 240),
            Region(320, 200, 590, 240)
        };

        var assigned = ColumnAssigner.Assign(regions, PageWidth);

        Assert.Equal(1, assigned[0].ColumnIndex);
        Assert.Equal(2, assigned[1].ColumnIndex);
        Assert.Equal(1, assigned[2].ColumnIndex);
        Assert.Equal(2, assigned[3].ColumnIndex);
    }

    [Fact]
    public void 通栏区域应保持零号并作为栏流分段边界()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(10, 100, 280, 140),
            Region(10, 200, 590, 240),
            Region(320, 300, 590, 340)
        };

        var assigned = ColumnAssigner.Assign(regions, PageWidth);

        Assert.Equal(0, assigned[1].ColumnIndex);
    }

    [Fact]
    public void 单栏或无稳定栏缝时保持通栏()
    {
        var single = new List<DocumentLayoutRegion>
        {
            Region(10, 100, 590, 140),
            Region(10, 200, 590, 240)
        };

        var assigned = ColumnAssigner.Assign(single, PageWidth);

        Assert.All(assigned, region => Assert.Equal(0, region.ColumnIndex));
    }

    [Fact]
    public void 栏缝切出过窄列时应降级单栏()
    {
        // 空隙贴近页左缘会把页面切成 30pt + 570pt 两列，说明它是正文内部留白而非栏界
        var regions = new List<DocumentLayoutRegion>
        {
            Region(10, 100, 20, 140),
            Region(40, 100, 200, 140)
        };

        var assigned = ColumnAssigner.Assign(regions, PageWidth);

        Assert.All(assigned, region => Assert.Equal(0, region.ColumnIndex));
    }

    [Fact]
    public void 无Order双栏应按通栏分段并在段内先左后右()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(10, 300, 590, 340, columnIndex: 0),
            Region(320, 100, 590, 140, columnIndex: 2),
            Region(10, 100, 280, 140, columnIndex: 1),
            Region(10, 400, 280, 440, columnIndex: 1),
            Region(320, 400, 590, 440, columnIndex: 2)
        };

        var order = RegionOrderer.Order(regions);

        Assert.Equal([2, 1, 0, 3, 4], order);
    }

    [Fact]
    public void 有Order时同落点栏内表格按栏号跟随所属栏()
    {
        var regions = new List<DocumentLayoutRegion>
        {
            Region(10, 0, 590, 40, order: 1),
            Region(320, 100, 590, 140, columnIndex: 2),
            Region(10, 120, 280, 160, columnIndex: 1),
            Region(10, 400, 590, 700, order: 2)
        };

        var order = RegionOrderer.Order(regions);

        Assert.Equal([0, 2, 1, 3], order);
    }

    private static DocumentLayoutRegion Region(double left, double top, double right, double bottom,
        int? order = null, int columnIndex = 0)
        => new(DocumentRegionKind.Body, "plain text", 0.9, left, top, right, bottom, order,
            ColumnIndex: columnIndex);
}
