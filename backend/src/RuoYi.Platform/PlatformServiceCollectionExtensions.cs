using RuoYi.Api.Contracts.Caching;
using RuoYi.Application.System.Ports;
using RuoYi.Api.Contracts.Directory;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Messaging;
using RuoYi.Api.Contracts.Mqtt;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Api.Contracts.Translation;
using RuoYi.Platform.Health;
using RuoYi.Platform.Integration.IpLocation;
using RuoYi.Platform.Integration.Mqtt;
using RuoYi.Platform.Integration.Workflow;
using RuoYi.Platform.Messaging;
using RuoYi.Platform.Notifications;
using RuoYi.Platform.Notifications.Sms;
using RuoYi.Platform.Scheduling;
using RuoYi.Platform.Serialization.Encryption;
using RuoYi.Platform.Serialization.Translation;
using RuoYi.Platform.Serialization.Translation.Providers;
using RuoYi.Platform.Storage;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Platform;

/// <summary>
/// 运行时平台装配：IP 归属地、MQTT、工作流回调、对象存储、邮件/短信通知、
/// 字段加密与翻译、调度日志落库、集成事件默认传输、健康检查。
/// </summary>
public static class PlatformServiceCollectionExtensions
{
    public static IServiceCollection AddRuoYiPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        // IP 归属地（源 AddressUtils/RegionUtils）：ip2region xdb 离线库延迟加载；
        // 文件缺失/损坏只降级为"未知"，不阻断启动与登录（登录用户与登录/操作日志共用）
        services.Configure<IpLocationOptions>(configuration.GetSection("Ip2Region"));
        services.AddSingleton<IIpRegionSearcher, Ip2RegionFileSearcher>();
        services.AddSingleton<IIpLocationService, IpLocationService>();

        // 工作流跨栈回调：出站默认关闭；命名客户端挂标准弹性管道（重试/超时），幂等由稳定事件键保证
        services.Configure<WorkflowCallbackOptions>(configuration.GetSection(WorkflowCallbackOptions.SectionName));
        services.AddHttpClient(WorkflowSidecarPublisher.HttpClientName, (sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1,
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<WorkflowCallbackOptions>>()
                    .CurrentValue.TimeoutSeconds)))
            .AddStandardResilienceHandler();
        services.AddSingleton<IProcessEventPublisher, WorkflowSidecarPublisher>();

        // MQTT 客户端（源 mica-mqtt）：默认关闭；发布端口供模块使用，宿主托管连接与订阅
        services.Configure<MqttOptions>(configuration.GetSection("Mqtt"));
        services.AddSingleton<MqttConnection>();
        services.AddSingleton<IMqttPublisher>(sp => sp.GetRequiredService<MqttConnection>());
        services.AddHostedService(sp => sp.GetRequiredService<MqttConnection>());

        // 对象存储：本地磁盘兜底 + 按 sys_oss_config 解析 S3 兼容配置
        services.Configure<OssOptions>(configuration.GetSection("Oss"));
        services.AddSingleton<LocalOssStorageProvider>();
        services.AddSingleton<IOssStorageProvider>(sp => sp.GetRequiredService<LocalOssStorageProvider>());
        services.AddScoped<IOssProviderResolver, OssProviderResolver>();

        // 通知类发送：邮件（SMTP）+ 短信聚合层（logging 兜底 / aliyun 真实发送）
        services.Configure<MailOptions>(configuration.GetSection("Mail"));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        // 短信非幂等，只设超时不挂自动重试管道
        services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.SectionName));
        services.AddHttpClient(SmsSenderRouter.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<LoggingSmsSender>();
        services.AddSingleton<ISmsSender, SmsSenderRouter>();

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
