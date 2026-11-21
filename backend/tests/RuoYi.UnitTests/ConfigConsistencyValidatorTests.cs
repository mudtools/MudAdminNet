using Microsoft.Extensions.Configuration;

using RuoYi.Infrastructure.Configuration;

namespace RuoYi.UnitTests;

/// <summary>
/// 配置一致性启动自检（纯函数）：把"要等到运行期才爆炸"的组合配置提前到启动期。
/// 每条规则既有正向（违规命中）也有反向（合规不误伤）用例。
/// </summary>
public sealed class ConfigConsistencyValidatorTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 空配置不应产生任何问题()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(), "Production"));
    }

    [Fact]
    public void 验证码启用但位数非法应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:NumberLength", "9")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("NumberLength"));
    }

    [Fact]
    public void 验证码启用且位数合法不应报错()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:NumberLength", "3"),
            ("Captcha:CharLength", "6")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 刷新令牌短于访问令牌应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:AccessTokenExpiresSeconds", "2592000"),
            ("Auth:RefreshTokenExpiresSeconds", "1800")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("RefreshTokenExpiresSeconds", error.Message);
    }

    [Fact]
    public void 刷新令牌等长或更长应放行()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:AccessTokenExpiresSeconds", "1800"),
            ("Auth:RefreshTokenExpiresSeconds", "5184000")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 任意来源加凭证在非开发环境应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Cors:AllowAnyOrigin", "true"),
            ("Cors:AllowCredentials", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("AllowAnyOrigin", warning.Message);
    }

    [Fact]
    public void 任意来源加凭证在开发环境不告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Cors:AllowAnyOrigin", "true"),
            ("Cors:AllowCredentials", "true")), "Development");

        Assert.Empty(issues);
    }

    [Fact]
    public void 推送启用但缓存连接为空应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Message:Enabled", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Redis:Configuration", warning.Message);
    }

    [Fact]
    public void 持久化调度缺连接串应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Scheduling:ConnectionString", error.Message);
    }

    [Fact]
    public void 广播选RabbitMQ但主机为空应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("HostName", error.Message);
    }

    [Fact]
    public void 非法时区应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Display:TimeZone", "Mars/Olympus")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Display:TimeZone", warning.Message);
    }

    [Fact]
    public void 告警只输出不阻断_错误项才抛异常()
    {
        var warnings = new List<string>();
        var warningOnly = Config(
            ("Cors:AllowAnyOrigin", "true"),
            ("Cors:AllowCredentials", "true"));

        var exception = Record.Exception(() =>
            ConfigConsistencyValidator.ValidateOrThrow(warningOnly, "Production", warnings.Add));

        Assert.Null(exception);
        Assert.Single(warnings);

        // 金丝雀：错误级配置必须真正拦住启动
        var fatal = Config(("Scheduling:UseAdoStore", "true"));
        var thrown = Assert.Throws<InvalidOperationException>(() =>
            ConfigConsistencyValidator.ValidateOrThrow(fatal, "Production", _ => { }));
        Assert.Contains("配置一致性自检失败", thrown.Message);
    }
}
