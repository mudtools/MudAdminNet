using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.UnitTests.Documents.Extraction.Layout;

/// <summary>一维栏心聚类：质心应贴近样本均值，最近质心映射不得使用固定中缝。</summary>
public sealed class ColumnCenterClustererTests
{
    [Fact]
    public void 质心应收敛到样本均值并按升序返回()
    {
        var centers = new[] { 100d, 110d, 120d, 480d, 500d, 520d };
        var initial = new[] { 300d, 301d };

        var refined = ColumnCenterClusterer.Refine(centers, initial);

        Assert.Equal([110d, 500d], refined);
    }

    [Fact]
    public void 最近质心映射应按距离而非固定阈值()
    {
        var centroids = new[] { 110d, 500d };

        Assert.Equal(0, ColumnCenterClusterer.Nearest(centroids, 250d));
        Assert.Equal(1, ColumnCenterClusterer.Nearest(centroids, 310d));
    }

    [Fact]
    public void 空输入或空质心应安全返回空()
    {
        Assert.Empty(ColumnCenterClusterer.Refine([], [10d]));
        Assert.Empty(ColumnCenterClusterer.Refine([10d], []));
    }
}
