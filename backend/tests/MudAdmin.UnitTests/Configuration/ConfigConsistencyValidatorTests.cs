using Microsoft.Extensions.Configuration;

using MudAdmin.Hosting.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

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
    public void AI已启用但未开启列加密在生产应拒绝启动()
    {
        // 模型密钥已迁入 sys_ai_model 且走 [EncryptField]：加密未开启时密钥会明文落库，
        // 非开发环境按安全基线拒绝启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("Encryption:Enabled"));
    }

    [Fact]
    public void AI已启用但未开启列加密在开发态只告警()
    {
        // 开发态保持零依赖开箱体验：只告警，不阻断启动
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true")), "Development");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Warning && issue.Message.Contains("Encryption:Enabled"));
        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error);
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
    public void AI已启用且列加密开启不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Enabled", "true"),
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "AES"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 外部向量提供程序缺少连接配置应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "Qdrant")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("QdrantEndpoint"));
    }

    [Fact]
    public void 外部向量提供程序配置完整时不应拒绝启动()
    {
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "Qdrant"),
            ("Ai:VectorStore:QdrantEndpoint", "http://127.0.0.1:6333")), "Production"));
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:VectorStore:Provider", "PgVector"),
            ("Ai:VectorStore:PgVectorConnectionString", "Host=127.0.0.1;Database=mudadmin")), "Production"));
    }

    [Fact]
    public void RAG重叠不小于分段目标应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:ChunkTargetChars", "100"),
            ("Ai:Rag:ChunkOverlapChars", "100")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("ChunkOverlapChars"));
    }

    [Fact]
    public void 检索候选上限超出系统常量应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RerankCandidateLimit", "200")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("系统上限"));
    }

    [Fact]
    public void 关键词候选上限超出系统常量应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:HybridSearchCandidateLimit", "101")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("HybridSearchCandidateLimit"));
    }

    [Fact]
    public void 检索候选上限取边界值应放行()
    {
        // 100 = AiRagOptions.MaxRetrievalCandidates（测试里写字面量以避免区域设置告警）
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RerankCandidateLimit", "100"),
            ("Ai:Rag:HybridSearchCandidateLimit", "100")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("检索候选上限"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("201")]
    public void 区域描述条数上限越界应拒绝启动(string maxCount)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeMaxCount", maxCount)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("RegionDescribeMaxCount"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("601")]
    public void 区域描述时长预算越界应拒绝启动(string budgetSeconds)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeBudgetSeconds", budgetSeconds)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
            && issue.Message.Contains("RegionDescribeBudgetSeconds"));
    }

    [Fact]
    public void 区域描述预算边界值与0应放行()
    {
        // 0 的语义来自 AiRagOptions：时长 0 = 不限时长，不是“关闭”；此处只确保不误报。
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeMaxCount", "200"),
            ("Ai:Rag:RegionDescribeBudgetSeconds", "0")), "Production");

        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error
            && (issue.Message.Contains("RegionDescribeMaxCount")
                || issue.Message.Contains("RegionDescribeBudgetSeconds")));
        Assert.Empty(ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescribeBudgetSeconds", "600")), "Production"));
    }

    [Fact]
    public void 开启区域描述但条数为0应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:RegionDescriptionEnabled", "true"),
            ("Ai:Rag:RegionDescribeMaxCount", "0")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
            && issue.Message.Contains("RegionDescriptionEnabled"));
        Assert.DoesNotContain(issues, issue => issue.Level == ConfigIssueLevel.Error);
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
        var warningOnly = Config(("Seeds:AutoSync", "false"));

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

    [Fact]
    public void 配了从库串但未开开关应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveConnectionString", "Server=slave;Database=x"),
            ("FreeSql:SlaveEnabled", "false")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("SlaveEnabled", warning.Message);
    }

    [Fact]
    public void 开了从库开关但没配串应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveEnabled", "true")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("SlaveConnectionString", warning.Message);
    }

    [Fact]
    public void 读写分离两键一致不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("FreeSql:SlaveConnectionString", "Server=slave;Database=x"),
            ("FreeSql:SlaveEnabled", "true")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 字段加密启用但算法为Base64应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "BASE64"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning && issue.Message.Contains("Base64"));
    }

    [Theory]
    [InlineData("AES", "short")]
    [InlineData("SM4", "0123456789abcdef00")]
    public void 对称密钥长度非法应拒绝启动(string algorithm, string password)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", password)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("UTF-8 长度"));
    }

    [Theory]
    [InlineData("RSA")]
    [InlineData("SM2")]
    public void 非对称算法缺密钥对应拒绝启动(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", "0123456789abcdef"),
            ("Encryption:PublicKey", "public"),
            ("Encryption:PrivateKey", "")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("PrivateKey"));
    }

    [Fact]
    public void Api与JobWorker应加载同一份字段加密配置()
    {
        var sharedPath = ConfigFileExtensions.ResolveRequired(ConfigFileExtensions.SharedFileName);
        var backendRoot = Directory.GetParent(sharedPath)!.FullName;
        IConfiguration Build(string host)
        {
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(sharedPath)
                .AddJsonFile(Path.Combine(backendRoot, host, "appsettings.json"))
                .Build();
            return configuration;
        }

        var api = Build("hosts/MudAdmin.Api");
        var worker = Build("hosts/MudAdmin.JobWorker");
        var apiValues = api.GetSection("Encryption").GetChildren()
            .ToDictionary(item => item.Key, item => item.Value);
        var workerValues = worker.GetSection("Encryption").GetChildren()
            .ToDictionary(item => item.Key, item => item.Value);

        Assert.NotEmpty(apiValues);
        Assert.Equal(apiValues, workerValues);
        // 共享配置刻意开启字段加密（默认算法 AES，Password 由开发文件/生产环境变量注入）；
        // 本用例只验证两宿主读到同一份配置，不应把"是否开启"固化成 false。
        Assert.True(api.GetValue("Encryption:Enabled", false));
        Assert.True(worker.GetValue("Encryption:Enabled", false));
    }

    [Fact]
    public void 字段加密启用但缺少秘钥应拒绝启动()
    {
        // sys_ai_model.api_key 等字段固定 [EncryptField(Aes)]，缺 Password 会拖到首次保存才抛
        // "AES 需要传入秘钥信息"；必须提前到启动期拦截
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Password", error.Message);
    }

    [Theory]
    [InlineData("DES")]
    [InlineData("99")]
    public void 字段加密算法非法值应拒绝启动(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Algorithm", error.Message);
    }

    [Theory]
    [InlineData("RSA")]
    [InlineData("SM2")]
    public void 非对称算法缺对称秘钥应只报一条错误(string algorithm)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", algorithm),
            ("Encryption:PublicKey", "public"),
            ("Encryption:PrivateKey", "private")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("Encryption:Password", error.Message);
        Assert.Contains("AES", error.Message);
    }

    [Fact]
    public void 字段加密未启用时不校验秘钥()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "false")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 字段加密启用且算法为AES不应误报()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Encryption:Enabled", "true"),
            ("Encryption:Algorithm", "AES"),
            ("Encryption:Password", "0123456789abcdef")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 关闭种子补种应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Seeds:AutoSync", "false")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Seeds:AutoSync", warning.Message);
    }

    [Fact]
    public void 限流缩放越界应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("RateLimit:ScalePercent", "0")), "Production");

        var error = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Error, error.Level);
        Assert.Contains("ScalePercent", error.Message);
    }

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

    [Fact]
    public void PDF导出上限大于Excel上限应告警()
    {
        // PDF 实际取两者较小者：配大了不生效也不报错，启动期提示一次
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Pdf:MaxExportRows", "9000"),
            ("Excel:MaxExportRows", "5000")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Pdf:MaxExportRows", warning.Message);
    }

    [Fact]
    public void PDF导出上限不大于Excel上限不应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Pdf:MaxExportRows", "5000"),
            ("Excel:MaxExportRows", "5000")), "Production");

        Assert.Empty(issues);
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
    public void 未知部署画像应告警()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(("Deployment:Profile", "MultiZone")), "Production");

        var warning = Assert.Single(issues);
        Assert.Equal(ConfigIssueLevel.Warning, warning.Level);
        Assert.Contains("Deployment:Profile", warning.Message);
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

    [Theory]
    [InlineData("Ai:Rag:Ocr:Concurrency", "0")]
    [InlineData("Ai:Rag:Ocr:Concurrency", "17")]
    [InlineData("Ai:Rag:Ocr:RecBatchLines", "-1")]
    [InlineData("Ai:Rag:Ocr:SpaceGapRatio", "11")]
    [InlineData("Ai:Rag:Ocr:PageTimeoutSeconds", "4")]
    [InlineData("Ai:Rag:Ocr:PageTimeoutSeconds", "601")]
    [InlineData("Ai:Rag:Ocr:LowConfidenceThreshold", "1.5")]
    public void OCR执行档位非法值应拒绝启动(string key, string value)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config((key, value)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains(key.Split(':')[^1]));
    }

    [Fact]
    public void OCR后端非法值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:Ocr:Backend", "Cuda")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("Backend"));
    }

    [Fact]
    public void OCR模型规格非法值应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:OcrModelSize", "Large")), "Production");

        Assert.Contains(issues,
            issue => issue.Level == ConfigIssueLevel.Error && issue.Message.Contains("OcrModelSize"));
    }

    [Theory]
    [InlineData("Ai:Rag:Layout:ScoreThreshold", "1.5")]
    [InlineData("Ai:Rag:Layout:Concurrency", "0")]
    [InlineData("Ai:Rag:Layout:Concurrency", "5")]
    [InlineData("Ai:Rag:Layout:MaxTablesPerPage", "-1")]
    public void 版面执行档位非法值应拒绝启动(string key, string value)
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config((key, value)), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains(key.Split(':')[^1]));
    }

    [Fact]
    public void OCR与版面合法显式值不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Rag:OcrModelSize", "Medium"),
            ("Ai:Rag:Ocr:Backend", "Cpu"),
            ("Ai:Rag:Ocr:Concurrency", "2"),
            ("Ai:Rag:Ocr:PageTimeoutSeconds", "30"),
            ("Ai:Rag:Layout:ScoreThreshold", "0.5"),
            ("Ai:Rag:Layout:Concurrency", "1"),
            ("Ai:Rag:Layout:MaxTablesPerPage", "12")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 技能注入上限不小于工具硬上限时应告警二次截断风险()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxInjectChars", "9000"),
            ("Ai:Tools:HardResultCharsCap", "8000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Warning
                                         && issue.Message.Contains("二次截断"));
    }

    [Fact]
    public void 技能注入上限明显小于工具硬上限不应误伤()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Skill:MaxInjectChars", "8000"),
            ("Ai:Tools:HardResultCharsCap", "24000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Empty(issues);
    }

    [Fact]
    public void 工具硬上限大于总预算应拒绝启动()
    {
        var issues = ConfigConsistencyValidator.FindIssues(Config(
            ("Ai:Tools:HardResultCharsCap", "60000"),
            ("Ai:Tools:MaxTotalResultChars", "48000")), "Production");

        Assert.Contains(issues, issue => issue.Level == ConfigIssueLevel.Error
                                         && issue.Message.Contains("HardResultCharsCap"));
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
