using System.Net;
using System.Text;

using Microsoft.Extensions.Configuration;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration;

/// <summary>配置自检问题级别</summary>
public enum ConfigIssueLevel
{
    /// <summary>可启动但存在风险（记录告警，不阻断）</summary>
    Warning,

    /// <summary>必然导致故障或安全失效（拒绝启动）</summary>
    Error,
}

/// <summary>单条配置自检问题</summary>
/// <param name="Level">级别</param>
/// <param name="Message">中文说明（含键名与整改方式）</param>
public sealed record ConfigIssue(ConfigIssueLevel Level, string Message);

/// <summary>
/// 配置一致性启动自检（纯函数，零依赖 DI）：
/// 把"要等到运行期才爆炸"的组合配置提前到启动期暴露，坚持
/// "宁可起不来也不静默失效"的取向。故意只做跨键一致性判断，不重复各 Options 类的取值范围校验。
/// 分级口径：Warning = 可启动但需人工确认；Error = 必然故障或安全失效。
/// </summary>
public static class ConfigConsistencyValidator
{
    /// <summary>收集全部问题（空集合表示通过）；纯函数便于单测。
    /// <paramref name="hostRole"/> 可选传入宿主角色（"api"/"worker"），用于校验 Scheduling:ManageOnly 的同键反义语义。</summary>
    public static IReadOnlyList<ConfigIssue> FindIssues(IConfiguration configuration, string environmentName,
        string? hostRole = null)
    {
        var issues = new List<ConfigIssue>();

        // 1) 验证码：开关打开但渲染参数非法 → 生成器无法给出可校验的算式；候选空间过小等于形同虚设
        // 只看显式声明：宿主 appsettings 已固定 Auth:CaptchaEnabled=true；未声明时按关闭处理，避免无配置用例被误报
        var captchaEnabled = configuration.GetValue("Auth:CaptchaEnabled", false);
        if (captchaEnabled)
        {
            var captchaDefaults = new CaptchaOptions();
            var captchaType = configuration.GetValue("Captcha:Type", captchaDefaults.Type) ?? captchaDefaults.Type;
            var numberLength = configuration.GetValue("Captcha:NumberLength", captchaDefaults.NumberLength);
            var charLength = configuration.GetValue("Captcha:CharLength", captchaDefaults.CharLength);
            var math = string.Equals(captchaType, "math", StringComparison.OrdinalIgnoreCase);
            if (math)
            {
                if (numberLength is < 1 or > 3)
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Auth:CaptchaEnabled=true 但 Captcha:NumberLength={numberLength} 非法（允许 1-3）"));
                }
                else if (numberLength < 2)
                {
                    // 1 位数 × 三种运算符：候选答案只有几十个，可被枚举
                    var level = HostEnvironmentNames.IsDevelopmentLike(environmentName)
                        ? ConfigIssueLevel.Warning
                        : ConfigIssueLevel.Error;
                    issues.Add(new ConfigIssue(level,
                        "Captcha:NumberLength=1 的算式候选空间过小（答案可枚举），生产请改为 ≥2 或改用 Type=char"));
                }
            }
            else if (charLength < 4)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Captcha:CharLength={charLength} 过短（type={captchaType}，至少 4 位才有足够候选空间）"));
            }
        }

        // 2) 令牌：refresh 短于 access 时，刷新必然在 access 失效后立刻失败
        // 未显式配置时取 AuthOptions 默认值（与运行期绑定一致），避免"只覆盖其中一个键"漏检
        var authDefaults = new AuthOptions();
        var accessExpires = configuration.GetValue<long?>("Auth:AccessTokenExpiresSeconds")
                            ?? authDefaults.AccessTokenExpiresSeconds;
        var refreshExpires = configuration.GetValue<long?>("Auth:RefreshTokenExpiresSeconds")
                             ?? authDefaults.RefreshTokenExpiresSeconds;
        if (accessExpires > 0 && refreshExpires > 0 && refreshExpires < accessExpires)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Auth:RefreshTokenExpiresSeconds({refreshExpires}) 小于 Auth:AccessTokenExpiresSeconds({accessExpires})：刷新令牌会先于访问令牌失效"));
        }

        // 2.1) JWT 签名密钥（仅 Api 需要：执行端不签发/校验令牌）。
        //      未安装（无数据库连接串，尚未完成安装向导）时允许缺失：认证装配对缺失密钥降级为进程内占位密钥，
        //      安装向导生成密钥前必须先能进入 /install/*，故未安装态不报；已安装却缺失 → 必然无法签发/校验令牌
        //      （登录全失效），拒绝启动。
        if (string.Equals(hostRole, "api", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(configuration["FreeSql:ConnectionString"])
            && Encoding.UTF8.GetByteCount(configuration["Jwt:IssuerSigningKey"] ?? string.Empty) < 32)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Jwt:IssuerSigningKey 缺失或长度不足 32 字节，但已配置数据库连接（视为已安装）：" +
                "无法签发/校验令牌，请通过 Jwt__IssuerSigningKey 注入或经安装向导生成"));
        }

        // 3) CORS：任意来源 + 允许凭证 = 反射任意 Origin；仅 Development/Local 可接受
        var allowAnyOrigin = configuration.GetValue("Cors:AllowAnyOrigin", false);
        var allowCredentials = configuration.GetValue("Cors:AllowCredentials", false);
        if (allowAnyOrigin && allowCredentials
            && !HostEnvironmentNames.IsDevelopmentLike(environmentName))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Cors:AllowAnyOrigin=true 且 AllowCredentials=true 等价反射任意 Origin（仅限开发环境），" +
                "生产请配置 AllowedOrigins 白名单并置 AllowCredentials=false；" +
                "应急可用环境变量 Cors__AllowAnyOrigin=false 覆盖，或 Cors__Enabled=false 临时关闭跨域"));
        }

        // 3.1) AllowAnyOrigin=true 时 AllowedOrigins 白名单被完全忽略——配了等于没配，提示收敛
        if (allowAnyOrigin
            && configuration.GetSection("Cors:AllowedOrigins").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Cors:AllowAnyOrigin=true 时 Cors:AllowedOrigins 白名单被忽略（反射任意来源）：确认是刻意配置，否则置 AllowAnyOrigin=false 收敛为白名单"));
        }

        // 4) 推送：先装后启的顺序提示（Redis 未就绪时 SSE 会降级为本节点投递）
        if (configuration.GetValue("Message:Enabled", false)
            && string.IsNullOrWhiteSpace(configuration["Redis:Configuration"]))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Message:Enabled=true 但 Redis:Configuration 为空：推送将降级为本节点投递，请先完成安装向导或注入缓存连接"));
        }

        // 5) 调度：AdoJobStore 无连接串时，故障会推迟到调度器初始化（启动未完成即崩）；
        //    Scheduling:ConnectionString 留空时调度与业务同库，回落 FreeSql:ConnectionString。
        //    开发态未完成安装（两个连接串都为空）允许启动以进入安装向导，此时调度自动回退 RAMJobStore。
        if (configuration.GetValue("Scheduling:UseAdoStore", false)
            && string.IsNullOrWhiteSpace(configuration["Scheduling:ConnectionString"])
            && string.IsNullOrWhiteSpace(configuration["FreeSql:ConnectionString"]))
        {
            var level = HostEnvironmentNames.IsDevelopmentLike(environmentName)
                ? ConfigIssueLevel.Warning
                : ConfigIssueLevel.Error;
            issues.Add(new ConfigIssue(level,
                "Scheduling:UseAdoStore=true 但 Scheduling:ConnectionString 与 FreeSql:ConnectionString 均为空（开发态将回退 RAMJobStore；生产必须配置调度/业务连接串）"));
        }

        if (configuration.GetValue("Scheduling:UseAdoStore", false)
            && configuration.GetValue("Scheduling:EnableClustering", true))
        {
            // provider 解析与 SchedulingAdoStore.Resolve 一致：调度库连接串存在时用 AdoProvider，否则回落业务库 provider
            var adoProvider = !string.IsNullOrWhiteSpace(configuration["Scheduling:ConnectionString"])
                ? configuration["Scheduling:AdoProvider"]
                : configuration["FreeSql:Provider"];
            if (string.Equals(adoProvider, "sqlite", StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    "Scheduling:EnableClustering=true 但 AdoJobStore 使用 SQLite（Quartz 禁止 SQLite 集群模式）：已按单机调度启动，多实例请改用 MySQL/PostgreSQL"));
            }
        }

        if (configuration.GetValue("Scheduling:Broadcast:Transport", "InProcess") is var transport
            && string.Equals(transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        {
            var broadcastHost = configuration["Scheduling:Broadcast:HostName"];
            if (string.IsNullOrWhiteSpace(broadcastHost))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    "Scheduling:Broadcast:Transport=RabbitMQ 但 HostName 为空：广播无法建立连接，请注入 Scheduling__Broadcast__HostName"));
            }
            else if (string.Equals(broadcastHost, "localhost", StringComparison.OrdinalIgnoreCase)
                     || (IPAddress.TryParse(broadcastHost, out var broadcastIp) && IPAddress.IsLoopback(broadcastIp)))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Scheduling:Broadcast:Transport=RabbitMQ 但 HostName={broadcastHost} 是回环地址：多实例部署下各节点连自己的本机 broker，广播必然失效"));
            }
            else if (string.Equals(configuration["Scheduling:Broadcast:UserName"] ?? "guest", "guest", StringComparison.Ordinal)
                     || string.Equals(configuration["Scheduling:Broadcast:Password"] ?? "guest", "guest", StringComparison.Ordinal))
            {
                // 键缺省即类默认 guest：RabbitMQ 默认禁止 guest 远程访问，配了 RabbitMQ 却没改凭据大概率连不上或裸奔
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    "Scheduling:Broadcast:Transport=RabbitMQ 但仍使用 guest 默认凭据（RabbitMQ 默认禁止 guest 远程访问）：生产请注入 Scheduling__Broadcast__UserName/Password"));
            }
        }

        // 5.1) MQTT：开开关必须给 broker；关了却声明订阅属"以为在收"的静默失效
        var mqttEnabled = configuration.GetValue("Mqtt:Enabled", false);
        var mqttHost = configuration["Mqtt:Host"];
        if (mqttEnabled && string.IsNullOrWhiteSpace(mqttHost))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Mqtt:Enabled=true 但 Mqtt:Host 为空：请注入 Mqtt__Host（不再默认连本机 127.0.0.1）"));
        }
        else if (!mqttEnabled
                 && configuration.GetSection("Mqtt:Subscriptions").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Mqtt:Enabled=false 但已声明 Mqtt:Subscriptions：订阅不会生效（设备注册等主题收不到消息），确认是刻意关闭"));
        }

        // 5.2) 短信：开开关却没有一套可用账号 → 验证码/通知静默退回日志实现
        if (configuration.GetValue("Sms:Enabled", false))
        {
            var smsOptions = new SmsOptions();
            configuration.GetSection(SmsOptions.SectionName).Bind(smsOptions);
            if (smsOptions.ResolveDefaultConfig() is null)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    "Sms:Enabled=true 但没有任何可用短信配置（缺 AccessKeyId/Secret/SignName/TemplateCode）：" +
                    "请由部署注入 Sms__Configs__<key>__*，否则短信会静默退回日志实现"));
            }
        }

        // 6) 时区：非法 IANA 标识会静默回退 UTC，导致导出与 Cron 解释偏移
        var timeZone = configuration["Display:TimeZone"];
        if (!string.IsNullOrWhiteSpace(timeZone)
            && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Display:TimeZone={timeZone} 不是本机可识别的时区标识，已回退 UTC（导出与 Cron 解释将偏移）"));
        }

        // 7) 读写分离：配了从库串却没开开关（或反之）→ 读写分离静默不生效
        var slaveConnection = configuration["FreeSql:SlaveConnectionString"];
        var slaveEnabled = configuration.GetValue("FreeSql:SlaveEnabled", false);
        if (!string.IsNullOrWhiteSpace(slaveConnection) && !slaveEnabled)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "FreeSql:SlaveConnectionString 已配置但 FreeSql:SlaveEnabled=false：读写分离不生效，读流量仍走主库"));
        }
        else if (slaveEnabled && string.IsNullOrWhiteSpace(slaveConnection))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "FreeSql:SlaveEnabled=true 但 FreeSql:SlaveConnectionString 为空：从库不会被创建，读流量仍走主库"));
        }

        // 8) 字段加密：Api/JobWorker 共用同一配置；只按默认算法校验其必需密钥，避免 RSA/SM2 被误要求 AES 密钥。
        //    显式 AES 标注字段在写入时另做 fail-closed 校验，防止 Encryption:Enabled=false 时明文落库。
        if (configuration.GetValue("Encryption:Enabled", false))
        {
            var rawAlgorithm = configuration["Encryption:Algorithm"];
            var algorithm = new EncryptionOptions().Algorithm;
            var validAlgorithm = true;
            if (!string.IsNullOrWhiteSpace(rawAlgorithm))
            {
                // 按枚举名解析并拒绝数字形态：非法值否则会落到非对称分支或静默通过
                var trimmed = rawAlgorithm.Trim();
                if (int.TryParse(trimmed, out _)
                    || !Enum.TryParse<EncryptAlgorithm>(trimmed, ignoreCase: true, out var parsed)
                    || !Enum.IsDefined(parsed))
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Encryption:Algorithm={rawAlgorithm} 非法：只接受 AES、SM4、RSA、SM2、Base64、Default"));
                    validAlgorithm = false;
                }
                else
                {
                    algorithm = parsed;
                }
            }

            if (validAlgorithm)
            {
                if (algorithm is EncryptAlgorithm.Default or EncryptAlgorithm.Base64)
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                        "Encryption:Enabled=true 但默认算法为 Base64（仅编码，无机密性）：敏感字段请改用 AES/SM4 并注入 Encryption:Password"));
                }

                if ((algorithm is EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2)
                    && (string.IsNullOrWhiteSpace(configuration["Encryption:PublicKey"])
                        || string.IsNullOrWhiteSpace(configuration["Encryption:PrivateKey"])))
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Encryption:Algorithm={algorithm} 时必须同时配置 Encryption:PublicKey 与 Encryption:PrivateKey"));
                }

                var password = configuration["Encryption:Password"];
                if (string.IsNullOrWhiteSpace(password))
                {
                    // 对称算法本身依赖 Password；RSA/SM2 下 sys_ai_model.api_key 等 [EncryptField(Aes)]
                    // 固定字段同样依赖它，缺失会在首次写入抛"AES 需要传入秘钥信息"
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        algorithm is EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2
                            ? "Encryption:Enabled=true 但 Encryption:Password 为空：sys_ai_model.api_key 等 [EncryptField(Aes)] 字段无法加密（首次写入抛\"AES 需要传入秘钥信息\"）；" +
                              "本地请使用 appsettings.Shared.Development.json 的开发口令，生产由环境变量 Encryption__Password 注入（16/24/32 位）"
                            : "Encryption:Enabled=true 但 Encryption:Password 为空：当前对称算法或 AES 标注字段无法加解密，请由 Api/JobWorker 同时注入 Encryption__Password"));
                }
                else if (algorithm is not (EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2))
                {
                    var keyBytes = Encoding.UTF8.GetByteCount(password);
                    var validLength = algorithm == EncryptAlgorithm.Sm4
                        ? keyBytes == 16
                        : keyBytes is 16 or 24 or 32;
                    if (!validLength)
                    {
                        var requirement = algorithm == EncryptAlgorithm.Sm4
                            ? "16 字节"
                            : "16/24/32 字节";
                        issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                            $"Encryption:Password 的 UTF-8 长度必须为 {requirement}（当前 {keyBytes} 字节），否则对称字段会在首次使用时失败"));
                    }
                }
            }
        }

        // 9) XSS 清洗上限：不在此处与 Excel:MaxImportBytes 比较——导入是 multipart（本就不清洗），
        //    两者比较会在默认配置下永久告警（误报）。超限行为由 XssMiddleware 的按路径采样告警揭示。

        // 9.1) 导出闸门：PDF 上限被 Excel 上限静默钳制（取较小者），配大了不生效也不报错
        var pdfRows = configuration.GetValue("Pdf:MaxExportRows", new PdfOptions().MaxExportRows);
        var excelRows = configuration.GetValue("Excel:MaxExportRows", new ExcelOptions().MaxExportRows);
        if (pdfRows > excelRows)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Pdf:MaxExportRows({pdfRows}) 大于 Excel:MaxExportRows({excelRows})：PDF 导出实际被钳制为 {excelRows} 行"));
        }

        // 10) AI：已启用但未开启列加密——模型密钥（sys_ai_model.api_key）会以明文落库
        // （docs/需求说明-05-AI.md）：非开发环境按安全基线拒绝启动，
        //       开发态保持告警（零依赖开箱体验）
        if (configuration.GetValue("Ai:Enabled", false)
            && !configuration.GetValue("Encryption:Enabled", false))
        {
            var aiPlainLevel = HostEnvironmentNames.IsDevelopmentLike(environmentName)
                ? ConfigIssueLevel.Warning
                : ConfigIssueLevel.Error;
            issues.Add(new ConfigIssue(aiPlainLevel,
                "Ai:Enabled=true 但 Encryption:Enabled=false：AI 模型密钥将以明文写入 sys_ai_model（生产必须开启列加密；开发态允许明文零依赖运行）"));
        }

        // 10.1) AI 知识库：外部向量提供程序必须一次性配齐连接信息，禁止静默回退
        var vectorOptions = new AiVectorStoreOptions();
        configuration.GetSection("Ai:VectorStore").Bind(vectorOptions);
        var vectorError = vectorOptions.GetValidationError();
        if (vectorError is not null)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error, vectorError));
        }

        // 10.2) AI 记忆/stdio 的部署依赖：开关打开但白名单为空等于"永不生效"，
        //       启动期提示而不是等到用户点击才暴露（记忆还要求至少一个启用的 Embedding 模型，属运行期数据，不在此校验）。
        //       远程文件解析的开关与白名单已统一到 Outbound:AiRemoteFile（见 OutboundPolicyOptionsValidator），此处不再重复。
        if (configuration.GetValue("Ai:Mcp:Stdio:Enabled", false)
            && !configuration.GetSection("Ai:Mcp:Stdio:AllowedCommands").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Mcp:Stdio:Enabled=true 但 AllowedCommands 为空：stdio MCP 服务不会生效"));
        }

        // 10.3) 技能注入预算与工具结果硬上限的跨键一致性（P2-2）：
        //   技能正文是"单工具结果"，若 MaxInjectChars 不小于单条硬上限，超长技能会被通用护栏二次截断，
        //   尽管护栏已做边界保留，仍可能挤压正文；从配置源头约束可降低触发概率。
        var toolRuntimeDefaults = new AiToolRuntimeOptions();
        var skillInjectChars = configuration.GetValue("Ai:Skill:MaxInjectChars",
            new AiSkillOptions().MaxInjectChars);
        var hardResultCharsCap = configuration.GetValue("Ai:Tools:HardResultCharsCap",
            toolRuntimeDefaults.HardResultCharsCap);
        var maxTotalResultChars = configuration.GetValue("Ai:Tools:MaxTotalResultChars",
            toolRuntimeDefaults.MaxTotalResultChars);
        if (hardResultCharsCap > 0 && maxTotalResultChars > 0 && hardResultCharsCap > maxTotalResultChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:Tools:HardResultCharsCap({hardResultCharsCap}) 不得大于 Ai:Tools:MaxTotalResultChars({maxTotalResultChars})"));
        }
        if (skillInjectChars > 0 && hardResultCharsCap > 0 && skillInjectChars >= hardResultCharsCap)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Ai:Skill:MaxInjectChars({skillInjectChars}) 应小于 Ai:Tools:HardResultCharsCap({hardResultCharsCap})：" +
                "否则超长技能结果会被通用工具护栏二次截断"));
        }

        var rag = configuration.GetSection("Ai:Rag");
        var ragDefaults = new AiRagOptions();
        if (rag.GetValue("MaxDocumentBytes", ragDefaults.MaxDocumentBytes) <= 0
            || rag.GetValue("MaxDocumentChars", ragDefaults.MaxDocumentChars) <= 0
            || rag.GetValue("MaxPdfPages", ragDefaults.MaxPdfPages) <= 0
            || rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars) <= 0
            || rag.GetValue("ChunkOverlapChars", ragDefaults.ChunkOverlapChars) < 0
            || rag.GetValue("RetrievalTimeoutSeconds", ragDefaults.RetrievalTimeoutSeconds) <= 0
            || rag.GetValue("IndexBatchSize", ragDefaults.IndexBatchSize) <= 0
            || rag.GetValue("IndexLeaseMinutes", ragDefaults.IndexLeaseMinutes) <= 0
            || rag.GetValue("MaxIndexAttempts", ragDefaults.MaxIndexAttempts) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag 的文档、分段、检索、批次、租约与重试上限必须为正数（重叠允许为 0）"));
        }
        var chunkTargetChars = rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars);
        var chunkOverlapChars = rag.GetValue("ChunkOverlapChars", ragDefaults.ChunkOverlapChars);
        if (chunkOverlapChars >= chunkTargetChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapChars 必须小于 ChunkTargetChars"));
        }
        else if (chunkOverlapChars * 2 > chunkTargetChars)
        {
            // 前缀回填语义下块文本长度 ≈ 目标 + 重叠，超过一半会让块体积逼近翻倍并制造大量近重复分段。
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapChars 不能超过 ChunkTargetChars 的一半（前缀回填语义下重叠过大会放大块体积）"));
        }

        //：软上限必须小于硬上限，否则告警永远不会触发，等于静默关闭能力。
        var maxDocumentChars = rag.GetValue("MaxDocumentChars", ragDefaults.MaxDocumentChars);
        var oneChunkSoftLimit = rag.GetValue("OneChunkSoftLimit", ragDefaults.OneChunkSoftLimit);
        var pageChunkSoftLimit = rag.GetValue("PageChunkSoftLimit", ragDefaults.PageChunkSoftLimit);
        if (oneChunkSoftLimit is < 0 || oneChunkSoftLimit >= maxDocumentChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Ai:Rag:OneChunkSoftLimit（{oneChunkSoftLimit}）应小于 MaxDocumentChars（{maxDocumentChars}），" +
                "否则超大块软告警不会生效"));
        }
        if (pageChunkSoftLimit < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:PageChunkSoftLimit 不能为负数（0 表示不告警）"));
        }

        //：候选规模上限必须显式校验。历史上这两处配置被 Math.Clamp(..., 1, 100) 静默截断，
        // 运维把值写成 200 不报错、不告警、不生效——“配置写了等于没写”比缺失更难查。
        // 超限直接拒绝启动；确需更大容量时抬 AiRagOptions.MaxRetrievalCandidates 常量并做容量评估。
        var hybridSearchCandidateLimit = rag.GetValue("HybridSearchCandidateLimit",
            ragDefaults.HybridSearchCandidateLimit);
        var rerankCandidateLimit = rag.GetValue("RerankCandidateLimit", ragDefaults.RerankCandidateLimit);
        if (hybridSearchCandidateLimit < 1 || rerankCandidateLimit < 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchCandidateLimit 与 Ai:Rag:RerankCandidateLimit 必须为正数"));
        }
        else if (hybridSearchCandidateLimit > AiRagOptions.MaxRetrievalCandidates
                 || rerankCandidateLimit > AiRagOptions.MaxRetrievalCandidates)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Ai:Rag 的检索候选上限（当前 {Math.Max(hybridSearchCandidateLimit, rerankCandidateLimit)}）超出系统上限 " +
                $"{AiRagOptions.MaxRetrievalCandidates}，请调小 HybridSearchCandidateLimit / RerankCandidateLimit " +
                "或联系管理员评估后提高 AiRagOptions.MaxRetrievalCandidates"));
        }

        // F：区域语义描述预算。抽取器对超预算的区域一律跳过，配成负数或过大值都不会报错，
        // 只会让“开了开关却永远没有描述 / 成本失控”继续静默——与同类问题，启动期拦住。
        // 注意 0 的语义按 AiRagOptions 口径：区域数为 0 = 不做区域描述；时长为 0 = 不限时长，均属合法。
        var regionDescribeMaxCount = rag.GetValue("RegionDescribeMaxCount", ragDefaults.RegionDescribeMaxCount);
        var regionDescribeBudgetSeconds = rag.GetValue("RegionDescribeBudgetSeconds",
            ragDefaults.RegionDescribeBudgetSeconds);
        if (regionDescribeMaxCount is < 0 or > 200)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RegionDescribeMaxCount 必须在 0~200 之间（0 表示不做区域描述，负数非法）"));
        }
        if (regionDescribeBudgetSeconds is < 0 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RegionDescribeBudgetSeconds 必须在 0~600 之间（0 表示不限时长，负数非法）"));
        }
        if (rag.GetValue("RegionDescriptionEnabled", ragDefaults.RegionDescriptionEnabled)
            && regionDescribeMaxCount == 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:RegionDescriptionEnabled=true 但 RegionDescribeMaxCount=0：不会产生任何区域语义描述，" +
                "纯图形/空表区域只剩版面标签占位，确认这是刻意配置"));
        }

        var chunkingStrategy = rag.GetValue("ChunkingStrategy", ragDefaults.ChunkingStrategy);
        if (!new[] { AiRagOptions.ChunkingStrategyRecursive, AiRagOptions.ChunkingStrategyTokenAware,
                    AiRagOptions.ChunkingStrategyHierarchical, AiRagOptions.ChunkingStrategySemantic }
                .Contains(chunkingStrategy, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkingStrategy 仅支持 Recursive、TokenAware、Hierarchical、Semantic"));
        }
        // OCR 模型规格（docs/需求说明-06-AI知识库.md）：非法值会让抽取静默落回 Small 并在 digest 里产生
        // “配置改了但摘要没变”的错觉，因此启动期直接拒绝。
        var ocrModelSize = rag.GetValue("OcrModelSize", ragDefaults.OcrModelSize);
        if (!DocumentOcrModelSizeParser.IsValid(ocrModelSize))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:OcrModelSize 仅支持 Tiny、Small、Medium"));
        }

        // OCR 执行档位：非法值一律 Error 拒绝启动，与 OcrModelSize 同口径。
        var ocr = configuration.GetSection("Ai:Rag:Ocr");
        var ocrDefaults = new AiRagOcrOptions();
        var backend = ocr.GetValue("Backend", ocrDefaults.Backend);
        if (!OcrBackendKindParser.IsValid(backend))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:Backend 仅支持 Cpu、Auto、Vulkan、Metal"));
        }
        else if (string.Equals(backend, "Metal", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsMacOS())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:Ocr:Backend=Metal 仅在 macOS 上可用，非 mac 平台将回退 CPU；如无 Mac 部署请改为 Cpu/Auto"));
        }
        var ocrConcurrency = ocr.GetValue("Concurrency", ocrDefaults.Concurrency);
        var lineWorkerCount = ocr.GetValue("LineWorkerCount", ocrDefaults.LineWorkerCount);
        var detIntraOpThreads = ocr.GetValue("DetIntraOpThreads", ocrDefaults.DetIntraOpThreads);
        var preprocessWorkerCount = ocr.GetValue("PreprocessWorkerCount", ocrDefaults.PreprocessWorkerCount);
        var detLimitSideLength = ocr.GetValue("DetLimitSideLength", ocrDefaults.DetLimitSideLength);
        var detBoxThreshold = ocr.GetValue("DetBoxThreshold", ocrDefaults.DetBoxThreshold);
        var detUnclipRatio = ocr.GetValue("DetUnclipRatio", ocrDefaults.DetUnclipRatio);
        var detMaxCandidates = ocr.GetValue("DetMaxCandidates", ocrDefaults.DetMaxCandidates);
        var recBatchLines = ocr.GetValue("RecBatchLines", ocrDefaults.RecBatchLines);
        var spaceGapRatio = ocr.GetValue("SpaceGapRatio", ocrDefaults.SpaceGapRatio);
        var pageTimeoutSeconds = ocr.GetValue("PageTimeoutSeconds", ocrDefaults.PageTimeoutSeconds);
        var lowConfidenceThreshold = ocr.GetValue("LowConfidenceThreshold", ocrDefaults.LowConfidenceThreshold);
        if (ocrConcurrency is < 1 or > 16 || lineWorkerCount is < 0 || detIntraOpThreads is < 0
            || preprocessWorkerCount is < 0 || preprocessWorkerCount > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:Concurrency 必须为 1..16；LineWorkerCount/DetIntraOpThreads 不能为负；PreprocessWorkerCount 为 0..16"));
        }
        if (detLimitSideLength is < 32 or > 4096 || detBoxThreshold is < 0 or > 1
            || detUnclipRatio is < 1 or > 3 || detMaxCandidates is < 1 or > 10_000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr 的 Det* 参数越界：DetLimitSideLength 32..4096、DetBoxThreshold 0..1、DetUnclipRatio 1..3、DetMaxCandidates 1..10000"));
        }
        // RecBatchLines 显式 0 会被组件构造直接抛 ArgumentOutOfRangeException，启动期拒绝而不是首次识别时崩。
        if (recBatchLines < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:RecBatchLines 不能为负；0 表示不显式设置（CPU 逐行 / GPU 自动 16）"));
        }
        if (spaceGapRatio is < 0 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:SpaceGapRatio 必须在 0..10 之间"));
        }
        if (pageTimeoutSeconds is < 5 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:PageTimeoutSeconds 必须在 5..600 之间"));
        }
        if (lowConfidenceThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:LowConfidenceThreshold 必须在 0..1 之间"));
        }

        // 版面/表格执行档位。
        var layoutSection = configuration.GetSection("Ai:Rag:Layout");
        var layoutDefaults = new AiRagLayoutOptions();
        var scoreThreshold = layoutSection.GetValue("ScoreThreshold", layoutDefaults.ScoreThreshold);
        var layoutConcurrency = layoutSection.GetValue("Concurrency", layoutDefaults.Concurrency);
        var maxTablesPerPage = layoutSection.GetValue("MaxTablesPerPage", layoutDefaults.MaxTablesPerPage);
        if (scoreThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:ScoreThreshold 必须在 0..1 之间"));
        }
        if (layoutConcurrency is < 1 or > 4)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:Concurrency 必须在 1..4 之间"));
        }
        if (maxTablesPerPage < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Layout:MaxTablesPerPage 不能为负（0 表示禁用表格结构识别）"));
        }
        // 版面关闭但印章识别开着：印章只能退回“整页检测”，每页多一次检测推理。
        // 配置本身可跑，只是成本高于预期，因此只告警不拒绝启动。
        if (rag.GetValue("SealRecognitionEnabled", ragDefaults.SealRecognitionEnabled)
            && !rag.GetValue("LayoutAnalysisEnabled", ragDefaults.LayoutAnalysisEnabled))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:LayoutAnalysisEnabled 为 false 且 SealRecognitionEnabled 为 true，" +
                "印章将退回整页检测（每页一次额外推理），如无印章文档建议关闭 SealRecognitionEnabled"));
        }
        var semanticPercentile = rag.GetValue("SemanticBreakpointPercentile", ragDefaults.SemanticBreakpointPercentile);
        if (semanticPercentile is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:SemanticBreakpointPercentile 必须在 0~1 之间"));
        }
        var chunkTargetTokens = rag.GetValue("ChunkTargetTokens", ragDefaults.ChunkTargetTokens);
        var chunkOverlapTokens = rag.GetValue("ChunkOverlapTokens", ragDefaults.ChunkOverlapTokens);
        if (chunkTargetTokens <= 0 || chunkOverlapTokens < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkTargetTokens 必须为正数且 ChunkOverlapTokens 不能为负"));
        }
        else if (chunkOverlapTokens >= chunkTargetTokens)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkTargetTokens 必须大于 ChunkOverlapTokens"));
        }
        else if (chunkOverlapTokens * 2 > chunkTargetTokens)
        {
            // token 窗口是真重叠（步长 = 窗口 - 重叠），过大不会像字符域那样膨胀块体积，但同样制造大量近重复窗口。
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ChunkOverlapTokens 不能超过 ChunkTargetTokens 的一半（重叠过大会制造大量近重复分段）"));
        }

        var rerankMaxCharsPerDocument = rag.GetValue("RerankMaxCharsPerDocument", ragDefaults.RerankMaxCharsPerDocument);
        var rerankMaxTotalChars = rag.GetValue("RerankMaxTotalChars", ragDefaults.RerankMaxTotalChars);
        if (rerankMaxCharsPerDocument <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RerankMaxCharsPerDocument 必须为正数"));
        }
        if (rerankMaxTotalChars < rerankMaxCharsPerDocument)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RerankMaxTotalChars 不得小于 RerankMaxCharsPerDocument"));
        }
        var redundancyThreshold = rag.GetValue("RedundancyThreshold", ragDefaults.RedundancyThreshold);
        if (redundancyThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RedundancyThreshold 必须在 0~1 之间"));
        }
        if (rag.GetValue("MaxContextTokens", ragDefaults.MaxContextTokens) < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MaxContextTokens 不能为负数（0 表示不限制）"));
        }
        var mmrLambda = rag.GetValue("MmrLambda", ragDefaults.MmrLambda);
        if (mmrLambda is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MmrLambda 必须在 0~1 之间"));
        }
        if (rag.GetValue("PgVectorHnswDimensionLimit", ragDefaults.PgVectorHnswDimensionLimit) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:PgVectorHnswDimensionLimit 必须为正数"));
        }
        if (rag.GetValue("ParentChildEnabled", ragDefaults.ParentChildEnabled)
            && rag.GetValue("ParentChunkTargetChars", ragDefaults.ParentChunkTargetChars)
                <= rag.GetValue("ChunkTargetChars", ragDefaults.ChunkTargetChars))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:ParentChunkTargetChars 必须大于 ChunkTargetChars（父块应大于子块）"));
        }
        var hybridSearchMode = rag.GetValue("HybridSearchMode", ragDefaults.HybridSearchMode);
        if (!new[]
            {
                AiRagOptions.HybridSearchModeAuto, AiRagOptions.HybridSearchModeLike,
                AiRagOptions.HybridSearchModeSqliteFts, AiRagOptions.HybridSearchModePostgresTrigram
            }
            .Contains(hybridSearchMode, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:HybridSearchMode 仅支持 Auto、Like、SqliteFts、PostgresTrigram"));
        }
        var fusionMode = rag.GetValue("FusionMode", ragDefaults.FusionMode);
        if (!new[] { AiRagOptions.FusionModeWeightedSum, AiRagOptions.FusionModeRrf }
            .Contains(fusionMode, StringComparer.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:FusionMode 仅支持 WeightedSum、Rrf"));
        }
        if (rag.GetValue("VectorSimilarityWeight", ragDefaults.VectorSimilarityWeight) is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSimilarityWeight 必须在 0~1 之间"));
        }
        // F2.4：文件名加权过大会让块向量偏离正文语义，上限 0.5。
        var fileNameEmbdWeight = rag.GetValue("FileNameEmbdWeight", ragDefaults.FileNameEmbdWeight);
        if (!double.IsFinite(fileNameEmbdWeight) || fileNameEmbdWeight is < 0 or > 0.5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:FileNameEmbdWeight 必须在 0~0.5 之间（0 表示不加权）"));
        }
        // 10.2) AI 知识库新增护栏（收窄口径）：越界值等于静默关闭能力
        if (rag.GetValue("QueryCondenseMaxHistoryTurns", ragDefaults.QueryCondenseMaxHistoryTurns) is < 1 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseMaxHistoryTurns 必须在 1~10 之间（多轮改写回看的历史轮次数）"));
        }
        if (rag.GetValue("QueryCondenseMaxOutputChars", ragDefaults.QueryCondenseMaxOutputChars) is < 16 or > 2000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseMaxOutputChars 必须在 16~2000 之间（改写结果过长会挤占检索预算）"));
        }
        if (rag.GetValue("QueryCondenseTimeoutSeconds", ragDefaults.QueryCondenseTimeoutSeconds) <= 0
            || rag.GetValue("QueryExpandTimeoutSeconds", ragDefaults.QueryExpandTimeoutSeconds) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryCondenseTimeoutSeconds 与 QueryExpandTimeoutSeconds 必须为正数"));
        }
        if (rag.GetValue("QueryExpandMaxVariants", ragDefaults.QueryExpandMaxVariants) is < 1 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:QueryExpandMaxVariants 必须在 1~10 之间（每个变体都要额外走一次检索）"));
        }
        if (rag.GetValue("EmbeddingCacheTtlSeconds", ragDefaults.EmbeddingCacheTtlSeconds) <= 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmbeddingCacheTtlSeconds 必须为正数"));
        }
        if (rag.GetValue("VectorSyncMaxRetries", ragDefaults.VectorSyncMaxRetries) is < 0 or > 5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSyncMaxRetries 必须在 0~5 之间（0 表示不重试）"));
        }
        if (rag.GetValue("VectorSyncRetryBaseMs", ragDefaults.VectorSyncRetryBaseMs) is < 1 or > 60000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:VectorSyncRetryBaseMs 必须在 1~60000 之间（指数退避基数）"));
        }
        if (rag.GetValue("AutoKeywordsTopN", ragDefaults.AutoKeywordsTopN) is < 1 or > 20
            || rag.GetValue("AutoQuestionsTopN", ragDefaults.AutoQuestionsTopN) is < 1 or > 20)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:AutoKeywordsTopN 与 AutoQuestionsTopN 必须在 1~20 之间"));
        }
        var keywordChannelWeight = rag.GetValue("KeywordChannelWeight", ragDefaults.KeywordChannelWeight);
        if (!double.IsFinite(keywordChannelWeight) || keywordChannelWeight is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:KeywordChannelWeight 必须在 0~1 之间"));
        }
        var retryThresholdFactor = rag.GetValue("EmptyRetryThresholdFactor",
            ragDefaults.EmptyRetryThresholdFactor);
        if (!double.IsFinite(retryThresholdFactor) || retryThresholdFactor is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmptyRetryThresholdFactor 必须在 0~1 之间"));
        }
        if (rag.GetValue("EmptyRetryTopKFactor", ragDefaults.EmptyRetryTopKFactor) is < 1 or > 5)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EmptyRetryTopKFactor 必须在 1~5 之间"));
        }
        var rankFeature = rag.GetSection("RankFeature");
        if (rankFeature.GetValue("TagWeight", ragDefaults.RankFeature.TagWeight) is < 0 or > 100
            || rankFeature.GetValue("FirstPageWeight", ragDefaults.RankFeature.FirstPageWeight) is < 0 or > 10
            || rankFeature.GetValue("HeadingWeight", ragDefaults.RankFeature.HeadingWeight) is < 0 or > 10
            || rankFeature.GetValue("QuestionBlockWeight", ragDefaults.RankFeature.QuestionBlockWeight) is < 0 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:RankFeature 各权重必须在 0~100（TagWeight）或 0~10（块重要度）之间"));
        }
        if (rag.GetValue("MaxEnhanceBlocksPerDocument", ragDefaults.MaxEnhanceBlocksPerDocument) < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:MaxEnhanceBlocksPerDocument 不能为负数（0 表示不做增强）"));
        }
        if (rag.GetValue("EnhanceConcurrency", ragDefaults.EnhanceConcurrency) is < 1 or > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceConcurrency 必须在 1~16 之间"));
        }
        if (rag.GetValue("EnhanceTimeoutSeconds", ragDefaults.EnhanceTimeoutSeconds) is < 1 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceTimeoutSeconds 必须在 1~600 之间"));
        }
        if (rag.GetValue("EnhancePerChunkTimeoutSeconds", ragDefaults.EnhancePerChunkTimeoutSeconds) is < 1 or > 120)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhancePerChunkTimeoutSeconds 必须在 1~120 之间"));
        }
        if (rag.GetValue("EnhanceMaxCharsPerChunk", ragDefaults.EnhanceMaxCharsPerChunk) is < 200 or > 100_000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:EnhanceMaxCharsPerChunk 必须在 200~100000 之间（单块送入增强提示词的字符上限）"));
        }
        if (vectorOptions.BuiltInMaxChunks < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:VectorStore:BuiltInMaxChunks 不能为负数（0 表示不限制）"));
        }
        // 11) 种子补种：关闭后菜单/字典变更不落库，容易被误判为"功能没上线"
        if (!configuration.GetValue("Seeds:AutoSync", true))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Seeds:AutoSync=false：新增菜单/字典/参数不会自动落库（仅安装期种子生效），确认这是刻意为之"));
        }

        // 12) 限流缩放：越界会把所有端点压到 0 或放到无穷（等于关闭防护）
        var scalePercent = configuration.GetValue("RateLimit:ScalePercent", 100);
        if (scalePercent is < 1 or > 1000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"RateLimit:ScalePercent={scalePercent} 越界（允许 1-1000）：100=原样，200=放宽一倍，50=收紧一半"));
        }

        // 13) 操作日志采集容量：超过列宽（2000）的配置必然被截断，等于无效配置
        var operLog = new OperLogOptions();
        var maxParamChars = configuration.GetValue("Logs:OperLog:MaxParamChars", operLog.MaxParamChars);
        var maxResultChars = configuration.GetValue("Logs:OperLog:MaxResultChars", operLog.MaxResultChars);
        var maxFailureResultChars = configuration.GetValue("Logs:OperLog:MaxFailureResultChars",
            operLog.MaxFailureResultChars);
        if (maxParamChars > 2000 || maxFailureResultChars > 2000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Logs:OperLog:MaxParamChars({maxParamChars})/MaxFailureResultChars({maxFailureResultChars}) 超过 sys_oper_log 列宽 2000，超长部分会被截断丢弃"));
        }

        if (maxResultChars > maxParamChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Logs:OperLog:MaxResultChars({maxResultChars}) 大于 MaxParamChars({maxParamChars})：响应体采集上限高于请求体，确认这是刻意配置"));
        }

        // 14) 部署形态画像：把"多实例/无执行端"变成可校验事实
        issues.AddRange(FindProfileIssues(configuration, environmentName));

        // 15) 本地对象存储根目录：Api 与执行端必须解析到同一物理目录。
        //     相对路径按各自宿主内容根解析；部署目录分叉时会静默指向不同磁盘目录，
        //     知识索引 Job 读不到 Api 上传的原文件（只在真正使用本地磁盘存储时才会发生）。
        var ossRootPath = configuration["Oss:RootPath"];
        if (!string.IsNullOrWhiteSpace(ossRootPath) && !Path.IsPathRooted(ossRootPath))
        {
            var cluster = string.Equals(
                configuration.GetValue<string>($"{DeploymentOptions.SectionName}:Profile"),
                DeploymentOptions.Cluster, StringComparison.OrdinalIgnoreCase);
            var crossDirectory = ossRootPath.Replace('\\', '/').Contains("..", StringComparison.Ordinal);
            if (cluster)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    $"Oss:RootPath={ossRootPath} 为相对路径：集群多实例无法共享本地磁盘，" +
                    "若使用本地存储请注入相同的绝对共享路径（Oss__RootPath），或改用 S3"));
            }
            else if (!HostEnvironmentNames.IsDevelopmentLike(environmentName) && crossDirectory)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    $"Oss:RootPath={ossRootPath} 是跨目录相对路径，会按各宿主内容根解析：" +
                    "Api 与 JobWorker 部署目录不同时会指向不同磁盘目录，知识索引将读不到原文件；" +
                    "分目录部署请注入相同的绝对路径（Oss__RootPath），或改用 S3"));
            }
        }

        // 16) 宿主角色与 Scheduling:ManageOnly 同键反义（最易配反）：按宿主显式校验
        var hostManageOnly = configuration.GetValue("Scheduling:ManageOnly", false);
        if (string.Equals(hostRole, "api", StringComparison.OrdinalIgnoreCase)
            && !hostManageOnly
            && !string.Equals(configuration.GetValue("Deployment:Profile", DeploymentOptions.SingleProfile),
                DeploymentOptions.ApiOnly, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Api 宿主 Scheduling:ManageOnly=false 且 Deployment:Profile≠ApiOnly：管理端将自行创建触发器，与 JobWorker 双跑（重复触发）；单进程部署应显式置 Profile=ApiOnly"));
        }
        else if (string.Equals(hostRole, "worker", StringComparison.OrdinalIgnoreCase) && hostManageOnly)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "JobWorker 宿主 Scheduling:ManageOnly=true：执行端不会创建触发器，所有定时任务停摆；执行端应保持 false"));
        }

        return issues;
    }

    /// <summary>按 <c>Deployment:Profile</c> 追加形态一致性规则</summary>
    private static IEnumerable<ConfigIssue> FindProfileIssues(IConfiguration configuration, string environmentName)
    {
        var profile = configuration.GetValue<string>($"{DeploymentOptions.SectionName}:Profile") ?? DeploymentOptions.SingleProfile;
        if (!DeploymentOptions.IsKnownProfile(profile))
        {
            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                $"Deployment:Profile={profile} 不是已知形态（Single/ApiOnly/Cluster/Demo），已按 Single 处理");
            yield break;
        }

        var manageOnly = configuration.GetValue("Scheduling:ManageOnly", false);

        if (string.Equals(profile, DeploymentOptions.ApiOnly, StringComparison.OrdinalIgnoreCase))
        {
            if (!manageOnly)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=ApiOnly 但 Scheduling:ManageOnly=false：Api 会自行创建触发器并执行任务");
            }

            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                "Deployment:Profile=ApiOnly：无执行端，工作流定时事件、调度日志清理等后台能力不会运行");
            yield break;
        }

        if (string.Equals(profile, DeploymentOptions.Cluster, StringComparison.OrdinalIgnoreCase))
        {
            var missing = new List<string>();
            if (!configuration.GetValue("Scheduling:UseAdoStore", false))
            {
                missing.Add("Scheduling:UseAdoStore=true");
            }

            if (!string.Equals(configuration.GetValue("Scheduling:InstanceRegistry", "Single"), "Redis",
                    StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("Scheduling:InstanceRegistry=Redis");
            }

            if (!string.Equals(configuration.GetValue("Scheduling:Broadcast:Transport", "InProcess"), "RabbitMQ",
                    StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("Scheduling:Broadcast:Transport=RabbitMQ");
            }

            if (missing.Count > 0)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Cluster 但多实例调度三键未就绪（会导致重复触发/分片不全）：" +
                    string.Join("、", missing));
            }

            if (!HostEnvironmentNames.IsDevelopmentLike(environmentName)
                && !configuration.GetSection(WebOptions.SectionName)
                    .GetSection(nameof(WebOptions.KnownProxies))
                    .GetChildren()
                    .Any())
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=Cluster 且 Web:KnownProxies 为空：经网关部署时登录日志/限流会按网关 IP 聚合");
            }

            yield break;
        }

        if (string.Equals(profile, DeploymentOptions.DemoProfile, StringComparison.OrdinalIgnoreCase))
        {
            // 公网暴露面：验证码与限流是共享账号的第一道闸门，关闭任一等于裸奔
            if (!configuration.GetValue("Auth:CaptchaEnabled", true))
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Demo 但 Auth:CaptchaEnabled=false：公网演示站点必须开启登录验证码，请注入 Auth__CaptchaEnabled=true");
            }

            if (!configuration.GetValue("RateLimit:Enabled", true))
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Demo 但 RateLimit:Enabled=false：公网演示站点必须开启端点限流，请注入 RateLimit__Enabled=true");
            }

            // 共享账号凭据公开，验证码是第一道闸门：默认 1 位数算式候选答案可枚举，
            // Demo 必须显式抬高候选空间（与通用规则无关，画像内直接断言，避免依赖环境名判断）
            var demoCaptcha = new CaptchaOptions();
            var demoCaptchaType = configuration.GetValue("Captcha:Type", demoCaptcha.Type) ?? demoCaptcha.Type;
            var demoNumberLength = configuration.GetValue("Captcha:NumberLength", demoCaptcha.NumberLength);
            var demoCharLength = configuration.GetValue("Captcha:CharLength", demoCaptcha.CharLength);
            if (string.Equals(demoCaptchaType, "math", StringComparison.OrdinalIgnoreCase)
                && demoNumberLength < 2)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    $"Deployment:Profile=Demo 且 Captcha:Type=math 但 Captcha:NumberLength={demoNumberLength}：" +
                    "个位数算式候选答案可枚举，请注入 Captcha__NumberLength=2（或改用 Type=char 且 CharLength≥4）");
            }
            else if (!string.Equals(demoCaptchaType, "math", StringComparison.OrdinalIgnoreCase)
                && demoCharLength < 4)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    $"Deployment:Profile=Demo 且 Captcha:Type={demoCaptchaType} 但 Captcha:CharLength={demoCharLength}：" +
                    "字符验证码至少 4 位才有足够候选空间，请注入 Captcha__CharLength=4");
            }

            if (!HostEnvironmentNames.IsDevelopmentLike(environmentName)
                && !configuration.GetSection(WebOptions.SectionName)
                    .GetSection(nameof(WebOptions.KnownProxies))
                    .GetChildren()
                    .Any())
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=Demo 且 Web:KnownProxies 为空：经网关部署时登录日志/限流会按网关 IP 聚合");
            }

            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                "Deployment:Profile=Demo：公网演示站点应独立部署实例与数据库，禁止与内部环境共用同一库；" +
                "共享账号仅可访问白名单能力，运行期由 DemoSiteGuardHostedService 断言授权未越界");

            yield break;
        }

        // Single：任务清单已上移 Shared 的 SchedulingSlices，本端是否执行只由 ManageOnly 决定
    }

    /// <summary>存在 Error 级问题时抛异常；Warning 经 <paramref name="warn"/> 输出后继续启动。
    /// <paramref name="hostRole"/> 传 "api"/"worker" 以启用宿主语义校验。</summary>
    public static void ValidateOrThrow(IConfiguration configuration, string environmentName,
        Action<string>? warn = null, string? hostRole = null)
    {
        var issues = FindIssues(configuration, environmentName, hostRole);
        if (issues.Count == 0)
        {
            return;
        }

        foreach (var issue in issues.Where(issue => issue.Level == ConfigIssueLevel.Warning))
        {
            warn?.Invoke(issue.Message);
        }

        var errors = issues.Where(issue => issue.Level == ConfigIssueLevel.Error).Select(issue => issue.Message).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"配置一致性自检失败（环境 {environmentName}）：{string.Join("；", errors)}。");
        }
    }
}
