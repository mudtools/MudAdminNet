using System.Text;
using System.Text.Json;

using MudAdmin.Api.Serialization.SensitiveTerms;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// 业务敏感词改写引擎回归：
/// 默认编码器把中文写成 \uXXXX，必须令牌级解码后替换；最长优先、一次替换、凭证字段跳过。
/// </summary>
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
        Assert.Contains("\\u914D", Encoding.UTF8.GetString(escaped));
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
