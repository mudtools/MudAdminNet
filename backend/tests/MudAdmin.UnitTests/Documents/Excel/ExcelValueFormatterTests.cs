using MudAdmin.Documents.Excel;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.UnitTests.Documents.Excel;

/// <summary>转换表达式解析与双向映射（readConverterExp 语义）。</summary>
public class ExcelValueFormatterTests
{
    private static ExcelColumnAttribute Attr(string? expression) => new("列") { ReadConverterExp = expression };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 空表达式应解析为空集合(string? expression)
    {
        Assert.Empty(ExcelValueFormatter.ParseConverterExp(expression));
    }

    [Fact]
    public void 应按逗号拆分并去空白()
    {
        var pairs = ExcelValueFormatter.ParseConverterExp(" 0 = 正常 , 1 = 停用 ");

        Assert.Equal(2, pairs.Count);
        Assert.Equal("0", pairs[0].Key);
        Assert.Equal("正常", pairs[0].Value);
        Assert.Equal("停用", pairs[1].Value);
    }

    [Fact]
    public void 值中包含等号时应以首个等号分隔()
    {
        var pairs = ExcelValueFormatter.ParseConverterExp("a=b=c");

        Assert.Equal("a", Assert.Single(pairs).Key);
        Assert.Equal("b=c", pairs[0].Value);
    }

    [Theory]
    [InlineData("=无键")]
    [InlineData("无值=")]
    [InlineData("脏项")]
    public void 脏项应被跳过(string expression)
    {
        Assert.Empty(ExcelValueFormatter.ParseConverterExp(expression));
    }

    [Fact]
    public void 双向映射应可逆()
    {
        var attribute = Attr("0=正常,1=停用");

        Assert.Equal("停用", ExcelValueFormatter.ToLabel("1", attribute));
        Assert.Equal("1", ExcelValueFormatter.ToValue("停用", attribute));
    }

    [Fact]
    public void 未命中键应保持原样()
    {
        var attribute = Attr("0=正常");

        Assert.Equal("9", ExcelValueFormatter.ToLabel("9", attribute));
        Assert.Equal("未知", ExcelValueFormatter.ToValue("未知", attribute));
        Assert.Null(ExcelValueFormatter.ToLabel(null, attribute));
        Assert.Null(ExcelValueFormatter.ToValue(null, attribute));
    }
}
