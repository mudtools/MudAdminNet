using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 调度与设备消息规则用例：违规命中与合规不误伤成对覆盖，配置经聚合门面读取以保持与生产一致的合并语义。
/// </summary>
public sealed class SchedulingConfigRulesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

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
    public void 开发态持久化调度缺连接串只告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true")), "Development");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("FreeSql:ConnectionString", warning.Message);
    }

    [Fact]
    public void 持久化调度连接串缺省时应回落业务库连接串()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=mudadmin")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 合并执行端两切片JobStore模式不一致应拒绝启动()
    {
        // 合并执行端以 SchedulingAi 节存在为标志：Job 切片落 Ado 而 Ai 切片回退 RAM 时，
        // 管理端镜像读不到 Ai 触发器、AI 任务调度随执行端重启丢失，生产直接拒绝启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true"),
            ("SchedulingAi:InstanceId", "ai-worker-1"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=mudadmin")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("SchedulingAi:UseAdoStore", error.Message);
    }

    [Fact]
    public void 开发态合并执行端两切片JobStore模式不一致只告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true"),
            ("SchedulingAi:InstanceId", "ai-worker-1"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=mudadmin")), "Development");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
    }

    [Fact]
    public void 合并执行端两切片JobStore模式同值不应报错()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true"),
            ("SchedulingAi:UseAdoStore", "true"),
            ("SchedulingAi:InstanceId", "ai-worker-1"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=mudadmin")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 瘦宿主未声明Ai切片节时不应误伤()
    {
        // JobWorker/AiWorker 只绑定 Scheduling 节，不声明 SchedulingAi：即使未配置同值键也不告警
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:UseAdoStore", "true"),
            ("FreeSql:ConnectionString", "Server=127.0.0.1;Database=mudadmin")), "Production");

        Assert.Empty(issues);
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
    public void 广播RabbitMQ主机为回环应拒绝启动()
    {
        // 多实例部署下各节点连自己的本机 broker，广播必然失效：与"HostName 为空"同级，直接拒绝启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "localhost"),
            ("Scheduling:Broadcast:UserName", "mudadmin"),
            ("Scheduling:Broadcast:Password", "s3cret-mq")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("回环", error.Message);
    }

    [Fact]
    public void 广播RabbitMQ保持guest默认凭据应告警()
    {
        // 键缺省即类默认 guest：RabbitMQ 默认禁止 guest 远程访问，配了 RabbitMQ 却没改凭据要提示
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "10.0.0.5")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("guest", warning.Message);
    }

    [Fact]
    public void 广播RabbitMQ已改凭据不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Scheduling:Broadcast:Transport", "RabbitMQ"),
            ("Scheduling:Broadcast:HostName", "10.0.0.5"),
            ("Scheduling:Broadcast:UserName", "mudadmin"),
            ("Scheduling:Broadcast:Password", "s3cret-mq")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void MQTT启用但主机为空应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Mqtt:Enabled", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Mqtt:Host", error.Message);
    }

    [Fact]
    public void MQTT关闭却声明订阅应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Mqtt:Enabled", "false"),
            ("Mqtt:Subscriptions:0:Topic", "device/register")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Mqtt:Subscriptions", warning.Message);
    }

    [Fact]
    public void MQTT启用且主机齐备不应报错()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Mqtt:Enabled", "true"),
            ("Mqtt:Host", "mqtt.internal")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 短信启用但无可用配置应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Sms:Enabled", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("短信配置", error.Message);
    }

    [Fact]
    public void 短信启用且账号齐备不应报错()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Sms:Enabled", "true"),
            ("Sms:Configs:aliyun:AccessKeyId", "ak"),
            ("Sms:Configs:aliyun:AccessKeySecret", "sk"),
            ("Sms:Configs:aliyun:SignName", "签名"),
            ("Sms:Configs:aliyun:TemplateCode", "SMS_1")), "Production");

        Assert.Empty(issues);
    }
}
