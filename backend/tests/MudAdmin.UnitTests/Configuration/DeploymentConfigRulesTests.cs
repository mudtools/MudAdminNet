using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 部署形态规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class DeploymentConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void 部署画像为ApiOnly时应提示无执行端()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "ApiOnly"),
            ("Scheduling:ManageOnly", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("无执行端", warning.Message);
    }

    [Fact]
    public void 部署画像为Cluster但调度三键缺失应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Cluster")), "Production");

        var error = Assert.Single(issues, issue => issue.Level == ConfigIssueLevel.Error);
        Assert.Contains("UseAdoStore", error.Message);
        Assert.Contains("InstanceRegistry", error.Message);
        Assert.Contains("Transport", error.Message);
    }

    [Fact]
    public void 部署画像为Cluster且三键齐备时仅提示代理配置()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Cluster"),
            ("Scheduling:UseAdoStore", "true"),
            ("Scheduling:ConnectionString", "Server=x;Database=q"),
            ("Scheduling:InstanceRegistry", "Redis"),
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "rabbitmq.internal"),
            ("Scheduling:Broadcast:UserName", "mudadmin"),
            ("Scheduling:Broadcast:Password", "s3cret-mq")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("KnownProxies", warning.Message);
    }

    [Fact]
    public void 未知部署画像应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Deployment:Profile", "MultiZone")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Deployment:Profile", warning.Message);
    }

    [Fact]
    public void Api宿主ManageOnly为false应告警双跑()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:ManageOnly", "false")), "Production", hostRole: "api");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("双跑", warning.Message);
    }

    [Fact]
    public void Api宿主单进程部署应放行ManageOnly为false()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "ApiOnly"),
            ("Scheduling:ManageOnly", "false")), "Production", hostRole: "api");

        // ApiOnly 画像下 Api 自行执行任务是刻意形态，宿主语义规则不再叠加告警
        Assert.DoesNotContain(issues, issue => issue.Message.Contains("双跑"));
    }

    [Fact]
    public void Api宿主ManageOnly为true不应告警()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:ManageOnly", "true")), "Production", hostRole: "api"));
    }

    [Fact]
    public void 执行端ManageOnly为true应告警任务停摆()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:ManageOnly", "true")), "Production", hostRole: "worker");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("停摆", warning.Message);
    }

    [Fact]
    public void 执行端ManageOnly为false不应告警()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:ManageOnly", "false")), "Production", hostRole: "worker"));
    }

    [Fact]
    public void 非开发环境使用跨目录相对存储根目录应告警()
    {
        // 相对路径按各宿主内容根解析：分目录部署时 Api 与 JobWorker 会指向不同磁盘目录
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Oss:RootPath", "../MudAdmin.Api/upload")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Oss:RootPath", warning.Message);
    }

    [Fact]
    public void 开发环境使用跨目录相对存储根目录不应告警()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Oss:RootPath", "../MudAdmin.Api/upload")), "Development"));
    }

    [Fact]
    public void 集群部署使用相对存储根目录应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Cluster"),
            ("Scheduling:UseAdoStore", "true"),
            ("Scheduling:ConnectionString", "Server=x;Database=q"),
            ("Scheduling:InstanceRegistry", "Redis"),
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "rabbitmq.internal"),
            ("Scheduling:Broadcast:UserName", "mudadmin"),
            ("Scheduling:Broadcast:Password", "s3cret-mq"),
            ("Oss:RootPath", "upload")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("Oss:RootPath"));
    }

    [Fact]
    public void 绝对存储根目录不应告警()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Oss:RootPath", Path.Combine(Path.GetTempPath(), "mudadmin-upload"))), "Production"));
    }

    [Fact]
    public void 部署画像应为已知形态之一且包含Demo()
    {
        Assert.True(DeploymentOptions.IsKnownProfile(DeploymentOptions.DemoProfile));
        Assert.False(DeploymentOptions.IsKnownProfile("PublicDemo"));
    }

    [Fact]
    public void 部署画像为Demo但关闭验证码应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "false")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("CaptchaEnabled"));
    }

    [Fact]
    public void 部署画像为Demo但关闭限流应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("RateLimit:Enabled", "false")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("RateLimit:Enabled"));
    }

    [Fact]
    public void 部署画像为Demo且验证码限流开启时仅提示独立部署与代理()
    {
        // 合规的 Demo 部署必须显式抬高验证码候选空间（见下一条用例），否则启动期即被拒
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "math"),
            ("Captcha:NumberLength", "2")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error);
        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("独立部署"));
        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("KnownProxies"));
    }

    [Fact]
    public void 部署画像为Demo但算式验证码仅一位应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "math"),
            ("Captcha:NumberLength", "1")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("NumberLength"));
    }

    [Fact]
    public void 部署画像为Demo在开发环境仍要求验证码候选空间()
    {
        // 通用规则在 Development 对 1 位算式只告警，Demo 画像必须无条件拒绝
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "math"),
            ("Captcha:NumberLength", "1")), "Development");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("NumberLength"));
    }

    [Fact]
    public void 部署画像为Demo但字符验证码少于四位应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "char"),
            ("Captcha:CharLength", "3")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("CharLength"));
    }

    [Fact]
    public void 部署画像为Demo且字符验证码四位不应报验证码错误()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo"),
            ("Auth:CaptchaEnabled", "true"),
            ("Captcha:Type", "char"),
            ("Captcha:CharLength", "4")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
                                             && issue.Message.Contains("Captcha"));
    }

    [Fact]
    public void 部署画像为Demo在开发环境不提示已知代理()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Deployment:Profile", "Demo")), "Development");

        Assert.DoesNotContain(issues, issue => issue.Message.Contains("KnownProxies"));
        Assert.Contains(issues, issue => issue.Message.Contains("独立部署"));
    }
}
