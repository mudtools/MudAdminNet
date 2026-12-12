using MudAdmin.Documents.Extraction.Layout;

namespace MudAdmin.UnitTests.Documents.Extraction.Layout;

/// <summary>
/// 页码形状 + 位置守卫（docs/需求说明-06-AI知识库.md §5.7/R8）：
/// 只有"长得像页码 + 落在页眉/页脚带"的短文本才允许丢弃；
/// 表格里的单价 <c>1</c>、年份 <c>2024</c> 必须保留，丢失表格数据的代价远高于多一行噪音。
/// </summary>
public sealed class PageNumberGuardTests
{
    private const double PageHeight = 841.89;

    [Theory]
    [InlineData("1")]
    [InlineData("12")]
    [InlineData(" 128 ")]
    [InlineData("- 7 -")]
    [InlineData("— 7 —")]
    [InlineData("iv")]
    [InlineData("XIV")]
    [InlineData("第 3 页")]
    [InlineData("第 3 页 共 20 页")]
    [InlineData("3 / 20")]
    public void 典型的页码形状应被识别(string text)
        => Assert.True(PageNumberGuard.IsPageNumber(text));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("2024 年度报告")]
    [InlineData("第五章 系统架构")]
    [InlineData("1.2 Background")]
    [InlineData("12345678901234567890")]  // 超过长度上限
    public void 非页码文本不应被误判(string text)
        => Assert.False(PageNumberGuard.IsPageNumber(text));

    [Fact]
    public void 页脚带内的数字应被丢弃()
        => Assert.True(PageNumberGuard.IsPageNumber("12", PageHeight, PageHeight - 60, PageHeight - 40));

    [Fact]
    public void 页眉带内的数字应被丢弃()
        => Assert.True(PageNumberGuard.IsPageNumber("12", PageHeight, 40, 60));

    [Fact]
    public void 页面中部的数字不应被丢弃()
    {
        // 表格单价/年份：形状与页码一样，位置不是（页中 420pt 附近）
        Assert.False(PageNumberGuard.IsPageNumber("1", PageHeight, 415, 430));
        Assert.False(PageNumberGuard.IsPageNumber("2024", PageHeight, 415, 430));
    }

    [Fact]
    public void 无几何时退化为只判形状()
        => Assert.True(PageNumberGuard.IsPageNumber("1", 0, 400, 420));
}
