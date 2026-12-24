using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.UnitTests.SharedKernel.Utils;

/// <summary>共享正则契约边界：跨模块标识符、单据编码、AI 资产键与文档占位符。</summary>
public sealed class ValidationPatternsTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("_", true)]
    [InlineData("Node_1", true)]
    [InlineData("1node", false)]
    [InlineData("node-id", false)]
    [InlineData("节点", false)]
    public void 跨模块标识符应限制首字符与字符集(string value, bool expected)
        => Assert.Equal(expected, ValidationPatterns.Identifier64().IsMatch(value));

    [Fact]
    public void 跨模块标识符最长64位()
    {
        Assert.True(ValidationPatterns.Identifier64().IsMatch(new string('A', 64)));
        Assert.False(ValidationPatterns.Identifier64().IsMatch(new string('A', 65)));
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("A_1", true)]
    [InlineData("ab", false)]
    [InlineData("_abc", false)]
    [InlineData("1abc", false)]
    public void 单据编码规则应为字母开头的三到六十四位(string value, bool expected)
        => Assert.Equal(expected, ValidationPatterns.BillRuleCode().IsMatch(value));

    [Fact]
    public void 单据编码规则最长64位()
    {
        Assert.True(ValidationPatterns.BillRuleCode().IsMatch("A" + new string('1', 63)));
        Assert.False(ValidationPatterns.BillRuleCode().IsMatch("A" + new string('1', 64)));
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("Remote-1_a", true)]
    [InlineData("_abc", false)]
    [InlineData("-abc", false)]
    [InlineData("a.b", false)]
    public void 带短横线标识应以字母开头(string value, bool expected)
        => Assert.Equal(expected, ValidationPatterns.DashedIdentifier64().IsMatch(value));

    [Fact]
    public void 带短横线标识最长64位()
    {
        Assert.True(ValidationPatterns.DashedIdentifier64().IsMatch("A" + new string('-', 63)));
        Assert.False(ValidationPatterns.DashedIdentifier64().IsMatch("A" + new string('-', 64)));
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("agent.v1-pro_2", true)]
    [InlineData("A", false)]
    [InlineData("1agent", false)]
    [InlineData("agent/a", false)]
    public void AI资产键应为小写字母开头(string value, bool expected)
        => Assert.Equal(expected, ValidationPatterns.AiAssetKey().IsMatch(value));

    [Fact]
    public void 文档占位符应捕获键名且支持混合文本()
    {
        var match = ValidationPatterns.TemplatePlaceholder().Match("合计：${order.amount[0]} 元");
        Assert.True(match.Success);
        Assert.Equal("order.amount[0]", match.Groups[1].Value);
        Assert.Empty(ValidationPatterns.TemplatePlaceholder().Matches("${} {{name}} ${名}"));
        Assert.Empty(ValidationPatterns.TemplatePlaceholder().Matches("${" + new string('a', 129) + "}"));
    }
}
