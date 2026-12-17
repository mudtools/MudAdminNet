using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 认证与跨域规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class AuthConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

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
    public void Api已安装却缺JWT签名密钥应拒绝启动()
    {
        // 已配置数据库连接（视为已安装）却缺签名密钥：无法签发/校验令牌，登录全失效 → 拒绝启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:ConnectionString", "Server=.;Database=mudadmin"),
            ("Jwt:IssuerSigningKey", "too-short")), "Production", hostRole: "api");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("Jwt:IssuerSigningKey"));
    }

    [Fact]
    public void Api未安装且缺JWT签名密钥不应报错以允许进入安装向导()
    {
        // 尚未配置数据库连接（安装向导完成前）：缺密钥属正常，认证降级为进程内占位密钥，不应产生任何 issue
        var issues = ConfigConsistencyValidator.FindIssues(Config(), "Production", hostRole: "api");

        Assert.DoesNotContain(issues, issue => issue.Message.Contains("Jwt:IssuerSigningKey"));
    }

    [Fact]
    public void 执行端不校验JWT签名密钥()
    {
        // JobWorker / AiWorker 不签发也不校验令牌，即使已安装也不应因 JWT 密钥缺失报错
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:ConnectionString", "Server=.;Database=mudadmin")), "Production", hostRole: "worker");

        Assert.DoesNotContain(issues, issue => issue.Message.Contains("Jwt:IssuerSigningKey"));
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
    public void 任意来源加凭证在非开发环境应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Cors:AllowAnyOrigin", "true"),
            ("Cors:AllowCredentials", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("AllowAnyOrigin", error.Message);
        // 错误文案必须给出可操作的逃生路径
        Assert.Contains("Cors__AllowAnyOrigin=false", error.Message);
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
    public void 验证码字符类型位数过短应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "char"),
            ("Captcha:CharLength", "2")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("CharLength", error.Message);
    }

    [Fact]
    public void 验证码字符类型位数充足不应报错()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "char"),
            ("Captcha:CharLength", "5")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 验证码一位算式在生产应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:NumberLength", "1")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("候选空间", error.Message);
    }

    [Fact]
    public void 验证码一位算式在开发态只告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:NumberLength", "1")), "Development");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
    }

    [Fact]
    public void 任意来源配了白名单应告警白名单被忽略()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Cors:AllowAnyOrigin", "true"),
            ("Cors:AllowedOrigins:0", "https://a.example.com")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("AllowedOrigins", warning.Message);
    }
}
