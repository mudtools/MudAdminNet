using System.Reflection;

using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Api.Contracts.Push;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Translation;
using RuoYi.Application.System.Ports;
using RuoYi.Infrastructure.Caching;
using RuoYi.Infrastructure.Identity;
using RuoYi.Infrastructure.Integration.IpLocation;
using RuoYi.Infrastructure.Ai;
using RuoYi.Infrastructure.Integration.Mqtt;
using RuoYi.Infrastructure.Integration.Workflow;
using RuoYi.Infrastructure.Notifications;
using RuoYi.Infrastructure.Notifications.Sms;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.DataPermission;
using RuoYi.Infrastructure.Persistence.Outbox;
using RuoYi.Infrastructure.Persistence.Repositories;
using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.Infrastructure.Serialization.Encryption;
using RuoYi.Infrastructure.Serialization.Translation;
using RuoYi.Infrastructure.Serialization.Translation.Providers;
using RuoYi.Infrastructure.Social;

using StackExchange.Redis;

namespace RuoYi.Infrastructure;

/// <summary>
/// 基础设施装配入口（宿主 Program.cs 调用）。
/// 注册：FreeSql（多库/过滤器/AOP/加密字段）、Redis 端口、Identity Stores + BCrypt、Token 服务、
/// 数据权限、仓储/工作单元、翻译与加密。
/// 注意：认证管道（JwtBearer 事件）、MVC 过滤器、中间件与 JSON 管线属于表示层，由 Api 装配；
/// 本层只提供后端适配能力，不引用 ASP.NET Core MVC。
/// </summary>
public static partial class InfrastructureExtensions
{
    public static IServiceCollection AddRuoYiInfrastructure(this IServiceCollection services,
        IConfiguration configuration, Assembly[]? moduleAssemblies = null)
    {
        // 统一时钟端口：业务代码禁止 DateTime.Now/Today，统一注入 TimeProvider（测试用 FakeTimeProvider）
        services.TryAddSingleton(TimeProvider.System);

        // 系统时区（唯一来源）：Excel 单元格/导出文件名与 Cron 解释共用；接口 JSON 一律 ISO 8601
        services.Configure<DisplayOptions>(configuration.GetSection(DisplayOptions.SectionName));

        // Web 宿主行为开关（HTTPS 跳转 / 可信代理链）与种子补种开关：统一经 IOptions 读取
        services.Configure<WebOptions>(configuration.GetSection(WebOptions.SectionName));
        services.Configure<SeedsOptions>(configuration.GetSection(SeedsOptions.SectionName));

        // Excel 资源闸门（行数/体积上限，缺省即启用；配置节缺失时保持默认值）
        services.Configure<ExcelOptions>(configuration.GetSection(ExcelOptions.SectionName));

        // 操作日志采集策略（容量上限 / 响应体开关 / 追加敏感字段）：配置节缺失时保持默认值
        services.Configure<OperLogOptions>(configuration.GetSection(OperLogOptions.SectionName));

        // 0) 字段加密配置（对应源 mybatis-encryptor；默认关闭，开启时才挂载 AOP）——
        //    唯一绑定点在基础设施，启动期决策复用同一份已绑定实例
        services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
        var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();
        if (encryption.Enabled)
        {
            encryption.Validate();
        }

        // 1) FreeSql 数据访问（延迟构建；加密开启时 postBuild 挂载加密字段 AOP；模块程序集透传给实体映射贡献点）
        // IOptions 与构建快照必须来自同一配置节，否则启动期种子补种会误判为“未配置数据库连接”。
        services.Configure<FreeSqlOptions>(configuration.GetSection("FreeSql"));
        services.AddRuoYiFreeSql(
            o => configuration.GetSection("FreeSql").Bind(o),
            encryption.Enabled
                ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>())
                : null,
            moduleAssemblies);

        // 1.1) 发件箱中继：所有宿主启动（多实例经行级租约抢占）；可用 Outbox:RelayEnabled 关闭
        services.Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"));
        services.AddHostedService<DomainEventOutboxRelay>();

        // 2) Redis：单一连接多路复用 + 三个语义端口（同一实例，避免多套连接/配置源）
        services.Configure<RedisOptions>(configuration.GetSection("Redis"));
        services.AddSingleton<IConnectionMultiplexer>(sp => LazyConnection.Create(() =>
        {
            var redisOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RedisOptions>>().Value;
            // 首次安装时缓存连接还没填：只在使用缓存能力时才给出可读提示，
            // 允许宿主正常启动，安装向导才能通过 /install/* 完成配置。
            if (!redisOptions.IsConfigured)
            {
                throw new InvalidOperationException(
                    "尚未配置缓存连接（Redis:Configuration）：请完成首次安装向导，或由运维在部署配置中填写");
            }

            // 库号唯一来源 Redis:Database（连接串里的 defaultDatabase 会被覆盖），启动打印生效值便于排障
            var redisLogger = sp.GetService<ILoggerFactory>()?.CreateLogger("RuoYi.Infrastructure.Redis");
            if (redisLogger is not null)
            {
                Log.RedisDatabaseInEffect(redisLogger, redisOptions.Database);
            }

            return ConnectionMultiplexer.Connect(RedisConnectionFactory.Build(redisOptions));
        }));
        services.AddSingleton<RedisService>();
        services.AddSingleton<ICacheStore>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IDistributedLock>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IAtomicScript>(sp => sp.GetRequiredService<RedisService>());
        // 发布/订阅总线（SSE 推送跨节点广播：主题 global:message）
        services.AddSingleton<IPubSubBus, Caching.RedisPubSub>();
        // 监控专用端口（键枚举/INFO/DBSIZE）；业务侧不注入，避免拿到键空间扫描能力
        services.AddSingleton<ICacheAdmin, RedisCacheAdmin>();
        services.AddMemoryCache();
        // 二级缓存（L1 内存 + L2 IDistributedCache，宿主注册 Redis backplane 后自动接入）：
        // 数据权限部门子树等读多写少场景使用；TryAdd 语义，宿主重复注册无副作用
        services.AddHybridCache();

        // 3) 当前用户上下文（消费方注入 ICurrentUser；写入入口由宿主认证管道调用）
        services.AddSingleton<ICurrentUser, CurrentUserAccessor>();

        // 3.1) 请求来源信息（IP/浏览器/OS）：默认空实现，Web 宿主用 HttpClientInfoAccessor 覆盖
        services.TryAddSingleton<IClientInfo, Context.NullClientInfo>();

        // 3.2) IP 归属地（源 AddressUtils/RegionUtils）：ip2region xdb 离线库延迟加载；
        //      文件缺失/损坏只降级为"未知"，不阻断启动与登录（登录用户与登录/操作日志共用）
        services.Configure<IpLocationOptions>(configuration.GetSection("Ip2Region"));
        services.AddSingleton<IIpRegionSearcher, Ip2RegionFileSearcher>();
        services.AddSingleton<IIpLocationService, IpLocationService>();

        // 3.5) AI（docs §5.8 + ai-config-remediation-plan）：
        //      sys_ai_model（运营层模型清单）→ AiModelRegistry（TTL 快照 + 变更失效）
        //      → IChatClient（OpenAI 兼容端点）→ ChatClientAgent（指令 + AIFunction 工具 + 会话快照）。
        //      MCP 服务端在宿主装配（ModelContextProtocol 的 Streamable HTTP），见 Api/Program.cs。
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.AddSingleton<RuoYi.Infrastructure.Ai.IAiChatClientProvider, OpenAiChatClientProvider>();
        // 模型清单：Singleton（快照跨请求复用）+ 端口转发，便于失效服务/命令共用同一实例
        services.AddSingleton<AiModelRegistry>();
        services.AddSingleton<RuoYi.Application.Ai.Ports.IAiModelRegistry>(
            provider => provider.GetRequiredService<AiModelRegistry>());
        // 跨实例失效：订阅 ai:model:changed（Redis 不可用时只告警，退化为 TTL 收敛）
        services.AddHostedService<AiModelInvalidationService>();
        // 管理端连通性测试（复用同一 IChatClient 管道）
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiModelProbe, AiModelProbe>();
        // P3 治理：用量归因（sys_ai_usage）+ 用户默认偏好（sys_ai_user_pref），均为 Scoped（依赖 Scoped IFreeSql）
        services.AddScoped<RuoYi.Application.Ai.Ports.IAiUsageStore, AiUsageStore>();
        services.AddScoped<RuoYi.Application.Ai.Ports.IAiUserPreferenceStore, AiUserPreferenceStore>();
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiToolService, AiToolService>();
        // 外部 MCP 工具（MCP 客户端）：未配置 Ai:McpServers 时零开销；连接失败只告警
        services.AddHttpClient(McpClientToolSource.HttpClientName,
            client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<RuoYi.Infrastructure.Ai.IMcpClientToolSource, McpClientToolSource>();
        // 同一个 Agent/会话实现同时暴露非流式与流式两个端口（共享 ai:session:{userId}:{sessionId} 快照）
        services.AddScoped<MafAiChatClient>();
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiChatClient>(
            provider => provider.GetRequiredService<MafAiChatClient>());
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiChatStreamClient>(
            provider => provider.GetRequiredService<MafAiChatClient>());
        // 运行时信息（/ai/config）与会话清理（DELETE /ai/session/{id}）
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiRuntimeInfoProvider, AiRuntimeInfoProvider>();
        services.AddScoped<RuoYi.Api.Contracts.Ai.IAiSessionStore, AiSessionStore>();

        // 3.4) 工作流跨栈回调（docs §5.6/R16）：出站默认关闭；
        //      命名客户端挂标准弹性管道（重试/超时），幂等由稳定事件键保证。
        //      注：原 Workflow:TimerEnabled 已删除——"是否定时扫描"由执行端 Scheduling:Jobs 单一决定。
        services.Configure<WorkflowCallbackOptions>(
            configuration.GetSection(WorkflowCallbackOptions.SectionName));
        services.AddHttpClient(WorkflowSidecarPublisher.HttpClientName, (sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1,
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<WorkflowCallbackOptions>>()
                    .CurrentValue.TimeoutSeconds)))
            .AddStandardResilienceHandler();
        services.AddSingleton<RuoYi.Api.Contracts.Events.IProcessEventPublisher, WorkflowSidecarPublisher>();

        // 3.3) MQTT 客户端（源 mica-mqtt）：默认关闭；发布端口供模块使用，宿主托管连接与订阅
        services.Configure<MqttOptions>(configuration.GetSection("Mqtt"));
        services.AddSingleton<MqttConnection>();
        services.AddSingleton<RuoYi.Api.Contracts.Mqtt.IMqttPublisher>(sp => sp.GetRequiredService<MqttConnection>());
        services.AddHostedService(sp => sp.GetRequiredService<MqttConnection>());

        // 4) 密码哈希端口（BCrypt，兼容 hutool 存量哈希；不引入 ASP.NET Core Identity 管线）
        services.AddSingleton<IPasswordVerifier, Security.BcryptPasswordService>();

        // 5) JWT 令牌 + 会话
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IUserSessionManager, UserSessionManager>();

        // 6) 数据权限
        services.AddScoped<IDataScopeService, DataScopeService>();

        // 6.0) 通知类发送：邮件（SMTP）+ 短信聚合层（logging 兜底 / aliyun 真实发送）+ 限流
        services.Configure<MailOptions>(configuration.GetSection("Mail"));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        // 短信聚合层（源 sms4j blends 多配置）：短信非幂等，只设超时不挂自动重试管道
        services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.SectionName));
        services.AddHttpClient(SmsSenderRouter.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<LoggingSmsSender>();
        services.AddSingleton<ISmsSender, SmsSenderRouter>();
        services.AddSingleton<IRateLimiter, RedisRateLimiter>();

        // 6.1) Excel 导出/导入（NPOI + [ExcelColumn] 映射层，§5.5）
        // 导出依赖 IDictService（Scoped，需读租户/请求上下文），故同为 Scoped；导入无状态，Singleton 即可
        services.AddScoped<IExcelExporter, Excel.ExcelExporter>();
        services.AddSingleton<IExcelImporter, Excel.ExcelImporter>();
        // 6.2) 导出文件名（展示时区时间戳）：模块控制器与宿主控制器共用
        services.AddScoped<IExcelExportNaming, Excel.ExcelExportNaming>();

        // 7) 持久化端口：工作单元 + 按聚合仓储（事务引擎 UnitOfWorkManager 与 Scoped IFreeSql 代理由 AddRuoYiFreeSql 注册）
        services.AddScoped<IUnitOfWork, FreeSqlUnitOfWork>();
        services.AddScoped<ISysConfigRepository, SysConfigRepository>();
        services.AddScoped<ISysDictTypeRepository, SysDictTypeRepository>();
        services.AddScoped<ISysDictDataRepository, SysDictDataRepository>();
        services.AddScoped<ISysDeptRepository, SysDeptRepository>();
        services.AddScoped<ISysPostRepository, SysPostRepository>();
        services.AddScoped<ISysRoleRepository, SysRoleRepository>();
        services.AddScoped<ISysMenuRepository, SysMenuRepository>();
        services.AddScoped<ISysUserRepository, SysUserRepository>();
        services.AddScoped<ISysNoticeRepository, SysNoticeRepository>();
        services.AddScoped<ISysAiModelRepository, SysAiModelRepository>();
        services.AddScoped<ISysMessageRepository, SysMessageRepository>();
        // 推送会话端口兜底：未挂载 SSE 的宿主（JobWorker/测试组合）可解析；Api 组合根 Replace 为 SseSessionManager
        services.AddSingleton<IPushSessionManager, Push.NullPushSessionManager>();
        // 跨模块消息服务（落库消息盒子 + 主题广播；SSE 实现 IPushSessionManager 由宿主持有）
        services.AddScoped<IMessageService, RuoYi.Application.System.SysMessageService>();
        services.AddScoped<ISysLogRepository, SysLogRepository>();
        services.AddScoped<ISysClientRepository, SysClientRepository>();
        services.AddScoped<ISysOssRepository, SysOssRepository>();
        // 系统目录只读端口（跨模块读用户/角色/岗位/部门；工作流设计器办理人选择）
        services.AddScoped<RuoYi.Api.Contracts.Directory.ISystemDirectory, Directories.SystemDirectory>();
        // 客户端运行期策略（clientid 拦截器：access_path / ip_whitelist / status）
        services.AddScoped<RuoYi.Api.Contracts.Directory.IClientPolicyReader, Directories.ClientPolicyReader>();

        // 8) 代码生成（M4）
        services.AddScoped<RuoYi.Application.Tool.Ports.IGenTableRepository, GenTableRepository>();
        services.AddScoped<RuoYi.Application.Tool.Ports.IGenDbTableReader, ReadModels.Tool.GenDbTableReader>();
        // 模板渲染器无状态（纯函数），单例即可
        services.AddSingleton<RuoYi.Application.Tool.GenCodeRenderer>();

        // 7.1) 对象存储：本地磁盘兜底 + 按 sys_oss_config 解析 S3 兼容配置
        services.Configure<OssOptions>(configuration.GetSection("Oss"));
        services.AddSingleton<Storage.LocalOssStorageProvider>();
        services.AddSingleton<IOssStorageProvider>(sp => sp.GetRequiredService<Storage.LocalOssStorageProvider>());
        services.AddScoped<IOssProviderResolver, Storage.OssProviderResolver>();
        services.AddScoped<ISysOssConfigRepository, SysOssConfigRepository>();
        // 读侧端口与写仓储分离：缓存回填/字典服务只读 VO，不触碰写仓储
        services.AddScoped<ISysDictDataReader, ReadModels.System.SysDictDataReader>();
        // 校验型读侧端口（子部门/用户/岗位关联计数），供部门与岗位用例使用
        services.AddScoped<ISysDeptReader, ReadModels.System.SysDeptReader>();
        services.AddScoped<ISysPostReader, ReadModels.System.SysPostReader>();
        services.AddScoped<ISysUserReader, ReadModels.System.SysUserReader>();
        services.AddScoped<ISysMenuReader, ReadModels.System.SysMenuReader>();

        // 7.1) 通用字典服务（缓存优先读路径；缓存写/失效由字典 CRUD 用例负责）
        services.AddScoped<IDictService, Dictionaries.DictService>();

        // 8) 序列化支撑：翻译服务（按类型键派发到各翻译实现，按请求注册以便复用请求级数据访问依赖）
        //    内置类型：字典/用户账号/用户昵称/部门名称/OSS 地址；模块可再注册 ITranslationProvider 扩展类型
        //    ID 型翻译经 Translation:Cache 配置节启用批量缓存（短 TTL + 负缓存，故障自动降级直查）
        services.Configure<TranslationCacheOptions>(configuration.GetSection(TranslationCacheOptions.SectionName));
        services.AddSingleton<ITranslationCacheInvalidator, TranslationCacheInvalidator>();
        services.AddScoped<ITranslationService, TranslationService>();
        services.AddScoped<ITranslationProvider, DictTranslationProvider>();
        services.AddScoped<ITranslationProvider, UserNameTranslationProvider>();
        services.AddScoped<ITranslationProvider, NicknameTranslationProvider>();
        services.AddScoped<ITranslationProvider, DeptNameTranslationProvider>();
        services.AddScoped<ITranslationProvider, OssUrlTranslationProvider>();
        services.AddSingleton<EncryptorManager>();

        // 9) 登录策略与用户装配
        services.Configure<AuthOptions>(configuration.GetSection("Auth"));
        services.AddScoped<ILoginUserBuilder, LoginUserBuilder>();
        services.AddScoped<LoginTokenIssuer>();
        services.AddScoped<PasswordLockPolicy>();
        services.AddScoped<IAuthStrategy, PasswordAuthStrategy>();
        services.AddScoped<IAuthStrategy, SmsAuthStrategy>();
        services.AddScoped<IAuthStrategy, EmailAuthStrategy>();
        services.AddScoped<IAuthStrategy, SocialAuthStrategy>();
        services.AddScoped<IAuthStrategy, XcxAuthStrategy>();

        // 9.1) 第三方登录基础设施（对应源 justauth 配置；内置 gitee/github/wechat/qq/weibo 等平台目录
        //       OAuth2 握手已落地，未收录平台配置 token-url/user-info-url 后走通用标准流程）
        services.Configure<SocialOptions>(configuration.GetSection("JustAuth"));
        // 出站 OAuth 调用命名客户端：15s 超时 + Polly 标准弹性（重试/超时，Microsoft.Extensions.Http.Resilience）
        services.AddHttpClient(SocialAuthProvider.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15))
            .AddStandardResilienceHandler();
        services.AddScoped<ISocialAuthProvider, Infrastructure.Social.SocialAuthProvider>();
        services.AddScoped<ISysSocialRepository, Persistence.Repositories.SysSocialRepository>();

        // 10) 健康检查（M4 存活/就绪分离）：就绪探针统一 tag ready，宿主 MapHealthChecks 按 tag 过滤；
        //      liveness 由宿主静态端点承担（进程存活不依赖外部组件）。MQTT 仅启用时纳入就绪。
        var healthChecks = services.AddHealthChecks()
            .AddCheck<Health.DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<Health.RedisHealthCheck>("redis", tags: ["ready"]);
        var mqttOptions = configuration.GetSection("Mqtt").Get<MqttOptions>() ?? new MqttOptions();
        if (mqttOptions.Enabled)
        {
            healthChecks.AddCheck<Health.MqttHealthCheck>("mqtt", tags: ["ready"]);
        }

        return services;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Redis 连接生效库号：{Database}（来源：Redis:Database）")]
        public static partial void RedisDatabaseInEffect(ILogger logger, int database);
    }
}
