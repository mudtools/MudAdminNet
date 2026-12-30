using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// AI 知识库 Claim Filter 与结构导航护栏：阈值组合、回落系数、超时、档位与导航上下限。
/// 越界配置会被静默降级，因此必须启动期拒绝。
/// </summary>
public sealed class AiKnowledgeRetrievalConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Theory]
    [InlineData("1.5")]
    [InlineData("-0.1")]
    public void Claim判定阈值越界应拒绝启动(string threshold)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimThreshold", threshold)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ClaimThreshold"));
    }

    [Fact]
    public void Claim阈值下限大于阈值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimThreshold", "0.4"),
            ("Ai:Rag:ClaimThresholdFloor", "0.5")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("不得大于"));
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("-0.1")]
    public void Claim删除比例上限越界应拒绝启动(string ratio)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimMaxRemovalRatio", ratio)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ClaimMaxRemovalRatio"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void Claim阈值回落系数必须在开区间内(string factor)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimThresholdRelaxFactor", factor)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ClaimThresholdRelaxFactor"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    public void Claim判定超时越界应拒绝启动(string timeout)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimTimeoutSeconds", timeout)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ClaimTimeoutSeconds"));
    }

    [Fact]
    public void Claim处理档位非法值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimFilterMode", "Bogus")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ClaimFilterMode"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    public void 导航深度越界应拒绝启动(string depth)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Navigate:MaxDepth", depth)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("MaxDepth"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("501")]
    public void 导航单返回节点数越界应拒绝启动(string nodes)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Navigate:MaxNodesPerCall", nodes)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("MaxNodesPerCall"));
    }

    [Fact]
    public void Claim与导航合法边界值应放行()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ClaimThreshold", "0.5"),
            ("Ai:Rag:ClaimThresholdFloor", "0.2"),
            ("Ai:Rag:ClaimMaxRemovalRatio", "0.3"),
            ("Ai:Rag:ClaimThresholdRelaxFactor", "0.8"),
            ("Ai:Rag:ClaimTimeoutSeconds", "30"),
            ("Ai:Rag:ClaimFilterMode", "Warning"),
            ("Ai:Rag:Navigate:MaxDepth", "3"),
            ("Ai:Rag:Navigate:MaxNodesPerCall", "500")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && (issue.Message.Contains("Claim") || issue.Message.Contains("Navigate")));
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("both")]
    public void 判定头模式非法应拒绝启动(string mode)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", mode)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("Judge:Head:Mode"));
    }

    [Fact]
    public void 远程模式缺端点或非绝对地址应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", "remote"),
            ("Ai:Rag:Judge:Head:Endpoint", "judge.internal/path")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("Head:Endpoint"));
    }

    [Theory]
    [InlineData("499")]
    [InlineData("60001")]
    public void 判定头超时越界应拒绝启动(string timeout)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", "local"),
            ("Ai:Rag:Judge:Head:TimeoutMs", timeout)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("TimeoutMs"));
    }

    [Fact]
    public void 判定头密钥引用过长应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", "remote"),
            ("Ai:Rag:Judge:Head:Endpoint", "https://judge.example.com/judge"),
            ("Ai:Rag:Judge:Head:ApiKeySecretRef", new string('x', 513))), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ApiKeySecretRef"));
    }

    [Theory]
    [InlineData("local")]
    [InlineData("off")]
    public void 本地与关闭模式合法配置应放行(string mode)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", mode),
            ("Ai:Rag:Judge:Head:TimeoutMs", "8000")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("Judge:Head"));
    }

    [Fact]
    public void 远程模式合法端点应放行()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Judge:Head:Mode", "remote"),
            ("Ai:Rag:Judge:Head:Endpoint", "https://judge.example.com/judge"),
            ("Ai:Rag:Judge:Head:TimeoutMs", "8000"),
            ("Ai:Rag:Judge:Head:ApiKeySecretRef", "secret:ai-judge-head")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("Judge:Head"));
    }
}
