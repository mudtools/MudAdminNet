using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System.Ports;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Messaging;
using MudAdmin.Api.Contracts.Mqtt;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Platform.Health;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Platform.Integration.Mqtt;
using MudAdmin.Platform.Integration.RemoteOptions;
using MudAdmin.Platform.Messaging;
using MudAdmin.Platform.Notifications;
using MudAdmin.Platform.Notifications.Push;
using MudAdmin.Platform.Notifications.Sms;
using MudAdmin.Platform.Scheduling;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.Platform.Serialization.Translation;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Platform;

/// <summary>
/// 运行时平台装配：IP 归属地、MQTT、工作流回调、对象存储、邮件/短信/原生推送通知、
/// 字段加密与翻译、调度日志落库、集成事件默认传输、健康检查。
/// </summary>
public static class PlatformServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        // IP 归属地（源 AddressUtils/RegionUtils）：ip2region xdb 离线库延迟加载；
        // 文件缺失/损坏只降级为"未知"，不阻断启动与登录（登录用户与登录/操作日志共用）
        services.Configure<IpLocationOptions>(configuration.GetSection("Ip2Region"));
        services.AddSingleton<IIpRegionSearcher, Ip2RegionFileSearcher>();
        services.AddSingleton<IIpLocationService, IpLocationService>();

        // MQTT 客户端（源 mica-mqtt）：默认关闭；发布端口供模块使用，宿主托管连接与订阅
        services.Configure<MqttOptions>(configuration.GetSection("Mqtt"));
        services.AddSingleton<MqttConnection>();
        services.AddSingleton<IMqttPublisher>(sp => sp.GetRequiredService<MqttConnection>());
        services.AddHostedService(sp => sp.GetRequiredService<MqttConnection>());

        // 对象存储：本地磁盘兜底 + 按 sys_oss_config 解析 S3 兼容配置
        services.Configure<OssOptions>(configuration.GetSection("Oss"));
        // 相对 RootPath 统一以宿主内容根为基准（与 Api 静态文件映射及 OssOptions 注释一致），
        // 消除对进程工作目录的依赖：dotnet run / 发布直跑 / 计划任务等启动方式的 CWD 各不相同，
        // 按目录解析会导致 Api 写入与执行端（JobWorker）读取、静态文件映射互相错位。
        // 解析后立即绝对化归一化，保证日志、比对与文件操作看到的是同一个规范路径。
        services.AddOptions<OssOptions>()
            .PostConfigure<IHostEnvironment>((oss, env) =>
            {
                if (string.IsNullOrWhiteSpace(oss.RootPath))
                {
                    oss.RootPath = "upload";
                }

                oss.RootPath = Path.GetFullPath(
                    Path.IsPathRooted(oss.RootPath)
                        ? oss.RootPath
                        : Path.Combine(env.ContentRootPath, oss.RootPath));
            });
        // 启动诊断：输出解析后的绝对根目录；显式配置但目录不存在时提示双宿主路径可能不一致。
        services.AddHostedService<OssStorageStartupDiagnostics>();
        services.AddSingleton<LocalOssStorageProvider>();
        services.AddSingleton<IOssStorageProvider>(sp => sp.GetRequiredService<LocalOssStorageProvider>());
        services.AddScoped<IKnowledgeFileStore, KnowledgeFileStore>();
        services.AddScoped<IOssProviderResolver, OssProviderResolver>();
        services.AddScoped<IStoredFileReader, StoredFileReader>();

        // 通知类发送：邮件（SMTP）+ 短信聚合层（logging 兜底 / aliyun 真实发送）
        services.Configure<MailOptions>(configuration.GetSection("Mail"));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        // 短信非幂等，只设超时不挂自动重试管道
        services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.SectionName));
        services.AddHttpClient(SmsSenderRouter.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<LoggingSmsSender>();
        services.AddSingleton<ISmsSender, SmsSenderRouter>();

        // 原生推送：默认关闭；开启但未声明任何供应商时启动拒绝，单个供应商缺配置可安全跳过。
        // 凭证仅由部署注入；命名 HttpClient 只设超时，不挂自动重试或重定向。
        services.Configure<NativePushOptions>(configuration.GetSection(NativePushOptions.SectionName));
        services.AddSingleton<IValidateOptions<NativePushOptions>, NativePushOptionsValidator>();
        services.AddOptions<NativePushOptions>().ValidateOnStart();
        services.AddHttpClient(FcmPushSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddHttpClient(ApnsPushSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddSingleton<FcmPushSender>(sp => new FcmPushSender(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(FcmPushSender.HttpClientName),
            sp.GetRequiredService<IOptionsMonitor<NativePushOptions>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<FcmPushSender>>()));
        services.AddSingleton<ApnsPushSender>(sp => new ApnsPushSender(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(ApnsPushSender.HttpClientName),
            sp.GetRequiredService<IOptionsMonitor<NativePushOptions>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<ApnsPushSender>>()));
        services.AddSingleton<INativePushSender, NativePushSenderRouter>();

        // 字段加密配置（对应源 mybatis-encryptor；默认关闭，开启时才挂载 AOP）
        services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
        var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();
        if (encryption.Enabled)
        {
            encryption.Validate();
        }

        services.AddSingleton<EncryptorManager>();

        // 序列化支撑：翻译服务（按类型键派发到各翻译实现，按请求注册以便复用请求级数据访问依赖）
        // 内置类型：字典/用户账号/用户昵称/部门名称/OSS 地址；模块可再注册 ITranslationProvider 扩展类型
        services.Configure<TranslationCacheOptions>(configuration.GetSection(TranslationCacheOptions.SectionName));
        services.AddSingleton<ITranslationCacheInvalidator, TranslationCacheInvalidator>();
        services.AddScoped<ITranslationService, TranslationService>();
        services.AddScoped<ITranslationProvider, DictTranslationProvider>();
        services.AddScoped<ITranslationProvider, UserNameTranslationProvider>();
        services.AddScoped<ITranslationProvider, NicknameTranslationProvider>();
        services.AddScoped<ITranslationProvider, DeptNameTranslationProvider>();
        services.AddScoped<ITranslationProvider, OssUrlTranslationProvider>();

        // 调度日志落库（执行器基类只依赖 IJobLogWriter 端口）
        services.AddScoped<IJobLogWriter, SysJobLogWriter>();

        // 表单远程数据源：只接受后台登记的 sourceKey；禁重定向/Cookie，出网校验在实现内完成
        services.Configure<RemoteOptionSourceOptions>(configuration.GetSection(RemoteOptionSourceOptions.SectionName));
        services.AddHttpClient(HttpRemoteOptionSource.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => PublicAddressGuard.CreateHandler("表单远程数据源 "));
        services.AddSingleton<IRemoteOptionSource, HttpRemoteOptionSource>();

        // 跨进程集成事件默认空实现：接入真实投递时由部署侧覆盖
        services.TryAddSingleton<IIntegrationEventTransport, NullIntegrationEventTransport>();

        // MQTT 就绪探针（仅启用时纳入）
        var mqttOptions = configuration.GetSection("Mqtt").Get<MqttOptions>() ?? new MqttOptions();
        if (mqttOptions.Enabled)
        {
            services.AddHealthChecks().AddCheck<MqttHealthCheck>("mqtt", tags: ["ready"]);
        }

        return services;
    }
}
