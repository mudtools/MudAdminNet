using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Expressions;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>表达式解析、求值与模板渲染：白名单子集的语法、优先级、只读函数与失败口径。</summary>
public sealed class AiExpressionEngineTests
{
    private readonly AiExpressionEvaluator _evaluator = new(TimeProvider.System);
    private readonly AiVariableTemplateRenderer _renderer = new(TimeProvider.System);

    [Theory]
    [InlineData("1 + 2 * 3", 7L)]
    [InlineData("(1 + 2) * 3", 9L)]
    [InlineData("10 % 3", 1L)]
    [InlineData("2 * (3 + 4) - 1", 13L)]
    [InlineData("-5 + 2", -3L)]
    [InlineData("1.5 + 1.5", 3D)]
    public void 算术与优先级应正确求值(string expression, object expected)
    {
        Assert.Equal(expected, Evaluate(expression));
    }

    [Theory]
    [InlineData("1 < 2", true)]
    [InlineData("'abc' == 'ABC'", true)]
    [InlineData("true && false", false)]
    [InlineData("false || true", true)]
    [InlineData("!(1 == 2)", true)]
    [InlineData("null == null", true)]
    public void 比较与逻辑运算应正确求值(string expression, bool expected)
    {
        Assert.Equal(expected, AiExpressionEvaluator.IsTruthy(Evaluate(expression)));
    }

    [Fact]
    public void 变量路径与下标选择器应按解析顺序求值()
    {
        var node = Parse("item.tags[0]");
        var (roots, functions) = AiExpressionEvaluator.CollectReferences(node);

        Assert.Contains("item", roots);
        Assert.Empty(functions);
    }

    [Fact]
    public void CollectReferences_应分别收集根与函数名()
    {
        var (_, functions) = AiExpressionEvaluator.CollectReferences(Parse("upper(name) == 'A' && length(tags) > 0"));
        Assert.Equal(["length", "upper"], functions.OrderBy(static name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void 关键字字面量不应被收集为变量引用()
    {
        var (roots, functions) = AiExpressionEvaluator.CollectReferences(Parse("enabled == true && state != null"));

        Assert.DoesNotContain("true", roots);
        Assert.DoesNotContain("false", roots);
        Assert.DoesNotContain("null", roots);
        Assert.Contains("enabled", roots);
        Assert.Contains("state", roots);
        Assert.True(AiExpressionEvaluator.IsTruthy(Evaluate("true")));
        Assert.False(AiExpressionEvaluator.IsTruthy(Evaluate("false")));
        Assert.Null(Evaluate("null"));
    }

    [Fact]
    public void 未声明函数求值应抛表达式异常()
    {
        var exception = Assert.Throws<AiExpressionException>(
            () => _evaluator.Evaluate(Parse("nope(1)"), _ => null));

        Assert.Equal(AiWorkflowCompileCodes.ConditionReferenceUnknown, exception.Code);
    }

    [Fact]
    public void 除零应抛表达式异常而非崩溃()
    {
        Assert.Throws<AiExpressionException>(() => _evaluator.Evaluate(Parse("1 / 0"), _ => null));
        Assert.Throws<AiExpressionException>(() => _evaluator.Evaluate(Parse("1 % 0"), _ => null));
    }

    [Theory]
    [InlineData("upper('ab')", "AB")]
    [InlineData("trim('  a  ')", "a")]
    [InlineData("length('abc')", 3L)]
    [InlineData("abs(-4)", 4D)]
    [InlineData("round(2.6)", 3L)]
    [InlineData("contains('Hello', 'ell')", true)]
    [InlineData("startswith('Hello', 'he')", true)]
    [InlineData("endswith('Hello', 'LO')", true)]
    [InlineData("join('-', 'a')", "a")]
    public void 只读函数白名单应正确求值(string expression, object expected)
    {
        Assert.Equal(expected, Evaluate(expression));
    }

    [Fact]
    public void join_数组参数应按分隔符拼接()
    {
        var resolverResult = new object?[] { "a", "b" };
        var value = _evaluator.Evaluate(
            Parse("join('-', tags)"),
            _ => resolverResult);

        Assert.Equal("a-b", value);
    }

    [Fact]
    public void 非法语法应抛异常并带问题码()
    {
        Assert.Throws<AiExpressionException>(() => Parse("1 +"));
        Assert.Throws<AiExpressionException>(() => Parse("(1"));
        Assert.Throws<AiExpressionException>(() => Parse("'unterminated"));
        Assert.Null(AiExpressionParser.TryParse("1 +", AiWorkflowCompileCodes.ConditionSyntax));
        Assert.NotNull(AiExpressionParser.TryParse("1", AiWorkflowCompileCodes.ConditionSyntax));
    }

    [Fact]
    public void 字符串转义应被保留()
    {
        Assert.Equal("a\nb", Evaluate("'a\\nb'"));
    }

    [Fact]
    public void 模板应渲染已声明变量()
    {
        var result = _renderer.Render("你好 {{name}}，共 {{count}} 条", path => path.Root switch
        {
            "name" => "张三",
            "count" => 3L,
            _ => null,
        });

        Assert.Equal("你好 张三，共 3 条", result.Text);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void 未知变量应保留占位并产生告警()
    {
        var result = _renderer.Render("{{known}}/{{missing}}", path => path.Root == "known" ? "k" : null);

        Assert.Equal("k/{{missing}}", result.Text);
        Assert.Contains(result.Warnings, warning => warning.Contains("missing", StringComparison.Ordinal));
    }

    [Fact]
    public void 未闭合与空占位应保留原文并告警()
    {
        var unclosed = _renderer.Render("a {{b", _ => null);
        Assert.Equal("a {{b", unclosed.Text);
        Assert.NotEmpty(unclosed.Warnings);

        var empty = _renderer.Render("a {{}} b", _ => null);
        Assert.Equal("a {{}} b", empty.Text);
        Assert.NotEmpty(empty.Warnings);
    }

    [Fact]
    public void 模板内函数调用应按白名单求值()
    {
        var result = _renderer.Render("{{upper(name)}}", _ => "abc");

        Assert.Equal("ABC", result.Text);
        Assert.Empty(result.Warnings);
    }

    private object? Evaluate(string expression)
        => _evaluator.Evaluate(Parse(expression), _ => null);

    private static AiExpressionNode Parse(string expression)
        => new AiExpressionParser(expression, AiWorkflowCompileCodes.ConditionSyntax).Parse();
}
