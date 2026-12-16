using MudAdmin.Documents.Print;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class HtmlPrintParserTests
{
    private static readonly Dictionary<string, string> Values = new() { ["name"] = "张三" };

    [Fact]
    public void 标题与段落解析为块并替换占位符()
    {
        var blocks = HtmlPrintParser.Parse("<h2>合同 ${name}</h2><p style=\"text-align:center\"><b>金额</b></p>", Values);

        var heading = Assert.IsType<HtmlParagraphBlock>(blocks[0]);
        Assert.Equal("合同 张三", heading.Text);
        Assert.Equal(2, heading.Level);
        Assert.False(heading.Bold);

        var paragraph = Assert.IsType<HtmlParagraphBlock>(blocks[1]);
        Assert.Equal("金额", paragraph.Text);
        Assert.True(paragraph.Bold);
        Assert.False(paragraph.Center);
    }

    [Fact]
    public void 表格按行列解析并替换占位符()
    {
        var blocks = HtmlPrintParser.Parse(
            "<table><tr><th>姓名</th><th>备注</th></tr><tr><td>${name}</td><td><i>加急</i></td></tr></table>", Values);

        var table = Assert.IsType<HtmlTableBlock>(Assert.Single(blocks));
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["姓名", "备注"], table.Rows[0]);
        Assert.Equal(["张三", "加急"], table.Rows[1]);
    }

    [Fact]
    public void 脚本与样式整段丢弃()
    {
        var blocks = HtmlPrintParser.Parse(
            "<style>p{color:red}</style><script>alert(1)</script><p>可见文本</p>", Values);

        var paragraph = Assert.IsType<HtmlParagraphBlock>(Assert.Single(blocks));
        Assert.Equal("可见文本", paragraph.Text);
    }

    [Fact]
    public void 未知占位符原样保留()
    {
        var blocks = HtmlPrintParser.Parse("<p>${unknown}</p>", Values);

        var paragraph = Assert.IsType<HtmlParagraphBlock>(Assert.Single(blocks));
        Assert.Equal("${unknown}", paragraph.Text);
    }

    [Fact]
    public void 无块级标签时按br分段并解码实体()
    {
        var blocks = HtmlPrintParser.Parse("第一行&lt;A&gt;<br/>第二行  ", Values);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("第一行<A>", Assert.IsType<HtmlParagraphBlock>(blocks[0]).Text);
        Assert.Equal("第二行", Assert.IsType<HtmlParagraphBlock>(blocks[1]).Text);
    }

    [Fact]
    public void 空文档解析为空块列表()
    {
        Assert.Empty(HtmlPrintParser.Parse("   ", Values));
    }

    [Fact]
    public void 纯文本剥离保留换行并去除行首尾空白()
    {
        Assert.Equal("甲\n乙", HtmlPrintParser.ToPlainText("  甲 <br> 乙  "));
    }
}
