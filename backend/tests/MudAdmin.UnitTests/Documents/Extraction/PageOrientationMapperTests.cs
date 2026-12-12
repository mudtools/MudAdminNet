using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 归一化坐标逆映射（docs/需求说明-06-AI知识库.md §4.2/§6.3）：
/// 正向光栅上的点/框经 <see cref="DocumentNormalizedPage.ToSource"/> 回到原始显示坐标，
/// 90°/270° 必须宽高交换且结果落在原始页边界内——这是全链路唯一的旋转换算点。
/// </summary>
public sealed class PageOrientationMapperTests
{
    private const double SourceWidth = 595.28;
    private const double SourceHeight = 841.89;

    [Fact]
    public void 未旋转时坐标原样透传()
    {
        var page = Normalized(0);

        Assert.Equal(new DocumentPoint(120, 300), page.ToSource(120, 300));
        Assert.Equal((10d, 20d, 30d, 40d), page.ToSourceBounds(10, 20, 30, 40));
    }

    [Fact]
    public void 顺时针90度应把左上角映射到左下角()
    {
        // 正向光栅尺寸交换：宽 = 原始高，高 = 原始宽
        var page = Normalized(90);
        Assert.Equal(SourceHeight, page.Page.PageWidth);
        Assert.Equal(SourceWidth, page.Page.PageHeight);

        // 正向左上角 (0,0) → 原始左下 (0, SourceHeight)
        Assert.Equal(new DocumentPoint(0, SourceHeight), page.ToSource(0, 0));
        // 正向右上角 (H,0) → 原始左上 (0,0)
        var topRight = page.ToSource(SourceHeight, 0);
        Assert.Equal(0, topRight.X, 6);
        Assert.Equal(0, topRight.Y, 6);
        // 正向右下角 (H,W) → 原始右上 (W,0)
        var bottomRight = page.ToSource(SourceHeight, SourceWidth);
        Assert.Equal(SourceWidth, bottomRight.X, 6);
        Assert.Equal(0, bottomRight.Y, 6);
    }

    [Fact]
    public void 顺时针180度应做双向取反()
    {
        var page = Normalized(180);

        Assert.Equal(new DocumentPoint(SourceWidth, SourceHeight), page.ToSource(0, 0));
        Assert.Equal(new DocumentPoint(0, 0), page.ToSource(SourceWidth, SourceHeight));
    }

    [Fact]
    public void 顺时针270度应把左上角映射到右上角()
    {
        var page = Normalized(270);

        Assert.Equal(new DocumentPoint(SourceWidth, 0), page.ToSource(0, 0));
        var bottomRight = page.ToSource(SourceHeight, SourceWidth);
        Assert.Equal(0, bottomRight.X, 6);
        Assert.Equal(SourceHeight, bottomRight.Y, 6);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void 旋转后包围盒仍落在原始页边界内且面积不变(int degrees)
    {
        var page = Normalized(degrees);
        var width = page.Page.PageWidth;
        var height = page.Page.PageHeight;

        // 覆盖正向光栅的一整块区域：逆映射后包围盒必须仍是一整页
        var (left, top, right, bottom) = page.ToSourceBounds(0, 0, width, height);

        Assert.Equal(0, left, 6);
        Assert.Equal(0, top, 6);
        Assert.Equal(SourceWidth, right, 6);
        Assert.Equal(SourceHeight, bottom, 6);
    }

    [Theory]
    [InlineData(0, 0.0, 0.0)]
    [InlineData(90, 0.0, 0.0)]
    [InlineData(180, 0.0, 0.0)]
    [InlineData(270, 0.0, 0.0)]
    [InlineData(0, 1.0, 1.0)]
    [InlineData(90, 1.0, 1.0)]
    public void 归一化坐标逆映射应等价于像素坐标逆映射(int degrees, double u, double v)
    {
        var page = Normalized(degrees);

        var fromNormalized = page.ToSourceNormalized(u, v);
        var fromPoint = page.ToSource(u * page.Page.PageWidth, v * page.Page.PageHeight);

        Assert.Equal(fromPoint.X, fromNormalized.X, 6);
        Assert.Equal(fromPoint.Y, fromNormalized.Y, 6);
    }

    /// <summary>构造归一化结果：90°/270° 时正向光栅宽高与原始页交换。</summary>
    private static DocumentNormalizedPage Normalized(int degrees)
    {
        var swapped = degrees is 90 or 270;
        var pageWidth = swapped ? SourceHeight : SourceWidth;
        var pageHeight = swapped ? SourceWidth : SourceHeight;
        var image = new DocumentPageImage(1, "image/png", [1, 2, 3],
            (int)Math.Round(pageWidth * 2), (int)Math.Round(pageHeight * 2), pageWidth, pageHeight);
        return new DocumentNormalizedPage(image, SourceWidth, SourceHeight, degrees, false);
    }
}
