using System.Text;
using System.Text.Json;

using MudAdmin.Api.Serialization.SensitiveTerms;

namespace MudAdmin.IntegrationTests.Sensitive;

/// <summary>
/// 业务敏感词改写引擎回归：
/// 默认编码器把中文写成 \uXXXX，必须令牌级解码后替换；最长优先、一次替换、凭证字段跳过。
/// </summary>
[Trait("Category", "Component")]
public class SensitiveTermRewriteTests
{
    [Fact]
    public void 原文与转义形式都应被替换()
    {
        var matcher = TermAliasMatcher.Create([("通信工程", "#TXGC#")]);

        var raw = Encoding.UTF8.GetBytes("{\"projectName\":\"通信工程一期\"}");
        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(raw, matcher, out var rawOutput));
        Assert.Equal("#TXGC#一期", ReadString(rawOutput, "projectName"));

        var escaped = JsonSerializer.SerializeToUtf8Bytes(new { projectName = "通信工程一期" });
        Assert.Contains("\\u901A", Encoding.UTF8.GetString(escaped));
        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(escaped, matcher, out var escapedOutput));
        Assert.Equal("#TXGC#一期", ReadString(escapedOutput, "projectName"));
    }

    [Fact]
    public void 多个规则同时命中时应取最长()
    {
        var matcher = TermAliasMatcher.Create([("通信", "#PW#"), ("通信工程", "#TXGC#")]);

        Assert.Equal("这是#TXGC#一期", matcher.Replace("这是通信工程一期"));
    }

    [Fact]
    public void 替换结果不应被再次替换()
    {
        var matcher = TermAliasMatcher.Create([("A", "B"), ("B", "C")]);

        Assert.Equal("B", matcher.Replace("A"));
    }

    [Fact]
    public void 凭证属性两向都跳过()
    {
        var matcher = TermAliasMatcher.Create([("通信工程", "#TXGC#")]);
        var body = Encoding.UTF8.GetBytes("{\"name\":\"通信工程\",\"password\":\"通信工程\",\"token\":\"#TXGC#\"}");

        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(body, matcher, out var output));
        Assert.Equal("#TXGC#", ReadString(output, "name"));
        Assert.Equal("通信工程", ReadString(output, "password"));
        Assert.Equal("#TXGC#", ReadString(output, "token"));

        var restoreMatcher = TermAliasMatcher.Create([("#TXGC#", "通信工程")]);
        var restoreBody = Encoding.UTF8.GetBytes("{\"name\":\"#TXGC#\",\"password\":\"#TXGC#\",\"token\":\"#TXGC#\"}");
        var restored = SensitiveTermJsonRewriter.TryRestoreJson(restoreBody, restoreMatcher, TermAliasMatcher.Empty,
            out var restoreOutput, out var guardHit);
        Assert.False(guardHit);
        Assert.True(restored);
        Assert.Equal("通信工程", ReadString(restoreOutput!, "name"));
        Assert.Equal("#TXGC#", ReadString(restoreOutput!, "password"));
        Assert.Equal("#TXGC#", ReadString(restoreOutput!, "token"));
    }

    [Fact]
    public void 输入还原应把别名替换为真实文本()
    {
        var matcher = TermAliasMatcher.Create([("#TXGC#", "通信工程")]);
        var body = Encoding.UTF8.GetBytes("{\"projectName\":\"#TXGC#一期\",\"tags\":[\"#TXGC#\"]}");

        Assert.True(SensitiveTermJsonRewriter.TryRestoreJson(body, matcher, TermAliasMatcher.Empty,
            out var output, out var guardHit));
        Assert.False(guardHit);
        Assert.Equal("通信工程一期", ReadString(output!, "projectName"));
    }

    [Fact]
    public void 写守卫应命中真实术语但跳过凭证字段()
    {
        var guard = TermAliasMatcher.Create([("通信工程", "通信工程")]);

        Assert.False(SensitiveTermJsonRewriter.TryRestoreJson(
            Encoding.UTF8.GetBytes("{\"projectName\":\"通信工程\"}"), TermAliasMatcher.Empty, guard,
            out _, out var hit));
        Assert.True(hit);

        Assert.False(SensitiveTermJsonRewriter.TryRestoreJson(
            Encoding.UTF8.GetBytes("{\"password\":\"通信工程\"}"), TermAliasMatcher.Empty, guard,
            out _, out var passwordHit));
        Assert.False(passwordHit);
    }

    [Theory]
    [InlineData("R&D")]
    [InlineData("<name>")]
    [InlineData("O'Reilly")]
    public void ASCII特殊字符应按默认编码器转义形式命中(string term)
    {
        var matcher = TermAliasMatcher.Create([(term, "#ALIAS#")]);
        var json = JsonSerializer.SerializeToUtf8Bytes(new { value = term });

        Assert.True(matcher.MayMatch(json));
        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(json, matcher, out var output));
        Assert.Equal("#ALIAS#", ReadString(output, "value"));
    }

    [Fact]
    public void 任意Unicode转义不应绕过响应改写()
    {
        var matcher = TermAliasMatcher.Create([("secret", "#SECRET#")]);
        var json = Encoding.UTF8.GetBytes("{\"value\":\"s\\u0065cret\"}");

        Assert.True(matcher.MayMatch(json));
        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(json, matcher, out var output));
        Assert.Equal("#SECRET#", ReadString(output, "value"));
    }

    [Fact]
    public void 任意Unicode转义不应绕过输入写守卫()
    {
        var guard = TermAliasMatcher.Create([("secret", "secret")]);

        Assert.False(SensitiveTermJsonRewriter.TryRestoreJson(
            Encoding.UTF8.GetBytes("{\"value\":\"s\\u0065cret\"}"), TermAliasMatcher.Empty, guard,
            out _, out var hit));
        Assert.True(hit);
    }

    [Fact]
    public void 凭证字段作用域不应泄漏到后续数组项()
    {
        var matcher = TermAliasMatcher.Create([("通信工程", "#TXGC#")]);
        var json = Encoding.UTF8.GetBytes("[{\"password\":\"通信工程\"},[\"通信工程\"]]");

        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(json, matcher, out var output));
        using var document = JsonDocument.Parse(output);
        Assert.Equal("通信工程", document.RootElement[0].GetProperty("password").GetString());
        Assert.Equal("#TXGC#", document.RootElement[1][0].GetString());
    }

    [Fact]
    public void 凭证字段整个子树两向都跳过()
    {
        var outputMatcher = TermAliasMatcher.Create([("通信工程", "#TXGC#")]);
        var outputJson = Encoding.UTF8.GetBytes("{\"password\":{\"name\":\"通信工程\"},\"name\":\"通信工程\"}");
        Assert.True(SensitiveTermJsonRewriter.TryRewriteJson(outputJson, outputMatcher, out var output));
        using var outputDocument = JsonDocument.Parse(output);
        Assert.Equal("通信工程", outputDocument.RootElement.GetProperty("password").GetProperty("name").GetString());
        Assert.Equal("#TXGC#", outputDocument.RootElement.GetProperty("name").GetString());

        var restoreMatcher = TermAliasMatcher.Create([("#TXGC#", "通信工程")]);
        var inputJson = Encoding.UTF8.GetBytes("{\"password\":{\"name\":\"#TXGC#\"},\"name\":\"#TXGC#\"}");
        Assert.True(SensitiveTermJsonRewriter.TryRestoreJson(inputJson, restoreMatcher, TermAliasMatcher.Empty,
            out var restored, out var hit));
        Assert.False(hit);
        using var inputDocument = JsonDocument.Parse(restored);
        Assert.Equal("#TXGC#", inputDocument.RootElement.GetProperty("password").GetProperty("name").GetString());
        Assert.Equal("通信工程", inputDocument.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public void 改写结果超过上限应失败且不产生部分报文()
    {
        var matcher = TermAliasMatcher.Create([("a", new string('b', 100))]);
        var json = Encoding.UTF8.GetBytes("{\"value\":\"aaaa\"}");

        Assert.False(SensitiveTermJsonRewriter.TryRewriteJson(json, matcher, 10, out var output, out var tooLarge));
        Assert.True(tooLarge);
        Assert.Empty(output);
    }

    [Fact]
    public void 输入还原应保留数字原文并支持注释和尾随逗号()
    {
        var matcher = TermAliasMatcher.Create([("#TXGC#", "通信工程")]);
        var body = Encoding.UTF8.GetBytes("{\"name\":\"#TXGC#\",\"value\":1.2300e+02,/*备注*/\"tags\":[\"#TXGC#\",],}");

        Assert.True(SensitiveTermJsonRewriter.TryRestoreJson(body, matcher, TermAliasMatcher.Empty,
            out var output, out var guardHit));
        Assert.False(guardHit);
        using var document = JsonDocument.Parse(output);
        Assert.Equal("通信工程", document.RootElement.GetProperty("name").GetString());
        Assert.Equal("1.2300e+02", document.RootElement.GetProperty("value").GetRawText());
        Assert.Equal("通信工程", document.RootElement.GetProperty("tags")[0].GetString());
    }

    [Fact]
    public void 输入顶层字符串应还原()
    {
        var matcher = TermAliasMatcher.Create([("#TXGC#", "通信工程")]);
        var body = Encoding.UTF8.GetBytes("\"#TXGC#\"");

        Assert.True(SensitiveTermJsonRewriter.TryRestoreJson(body, matcher, TermAliasMatcher.Empty,
            out var output, out var guardHit));
        Assert.False(guardHit);
        using var document = JsonDocument.Parse(output);
        Assert.Equal("通信工程", document.RootElement.GetString());
    }

    [Fact]
    public void 非JSON内容不应改写()
    {
        var matcher = TermAliasMatcher.Create([("通信工程", "#TXGC#")]);

        Assert.False(SensitiveTermJsonRewriter.TryRewriteJson(Encoding.UTF8.GetBytes("not json"), matcher, out _));
    }

    private static string? ReadString(byte[] utf8Json, string property)
    {
        using var document = JsonDocument.Parse(utf8Json);
        return document.RootElement.GetProperty(property).GetString();
    }
}
