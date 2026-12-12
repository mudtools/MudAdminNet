using MudAdmin.Documents.Extraction;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>PRD-20 §4.2.6 标题护栏：异常见正文/列表不误判，编号族可推断层级。</summary>
public sealed class HeadingGuardsTests
{
    [Theory]
    [InlineData("概述", true)]
    [InlineData("1.2 背景", true)]
    [InlineData("第二章 总则", true)]
    [InlineData("- 列表项", false)]
    [InlineData("| 编号 | 名称 |", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void 标题护栏应拒绝列表项表格行与空标题(string? text, bool expected)
    {
        Assert.Equal(expected, HeadingGuards.IsPlausibleHeading(text));
    }

    [Fact]
    public void 标题护栏应拒绝超长无空格正文与超词数句子()
    {
        Assert.False(HeadingGuards.IsPlausibleHeading(new string('长', 40)));
        Assert.False(HeadingGuards.IsPlausibleHeading(
            "one two three four five six seven eight nine ten eleven twelve thirteen"));
        Assert.True(HeadingGuards.IsPlausibleHeading(
            "one two three four five six seven eight nine ten eleven twelve"));
    }

    [Theory]
    [InlineData("1.2.3 细节", 3)]
    [InlineData("2 目标", 1)]
    [InlineData("第一章 总则", 1)]
    [InlineData("第 2 节 范围", 2)]
    [InlineData("第三条 定义", 3)]
    [InlineData("一、总则", 1)]
    [InlineData("概述", null)]
    public void 标题层级应按编号中文数字与法律条文推断(string text, int? expected)
    {
        Assert.Equal(expected, HeadingGuards.TryInferLevel(text));
    }
}
