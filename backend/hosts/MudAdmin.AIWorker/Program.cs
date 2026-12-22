using System.Globalization;

using MudAdmin.AI;
using MudAdmin.AI.Automation;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting;
using MudAdmin.Hosting.Observability;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Platform.Storage;

using Serilog;
using Serilog.Events;

// AI 索引执行端：装配嵌入/视觉转录与文档抽取，只注册 AiKnowledge.Core
// SchedulerName/TablePrefix = mudadmin-ai / QRTZ_AI_，与 JobWorker 物理隔离
ConsoleEncoding.EnsureUtf8();
var builder = Host.CreateApplicationBuilder(args);

// 配置加载顺序与 Api/JobWorker 一致（同一份 ConfigFileExtensions）
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

builder.Services.AddSerilog((services, cfg) =>
{
    LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
    cfg.Enrich.FromLogContext()
        .Enrich.With<TraceIdEnricher>()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File("logs/aiworker-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        .WriteTo.File("logs/aiworker-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30);
});

// 容器门禁：构建期 + 作用域校验
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
}));

// 跨键一致性自检：错误组合直接拒绝启动
ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "worker");

builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    // Mediator 注册面白名单：只登记 AiKnowledge.Core
    options.Assemblies = [typeof(AiKnowledgeModule)];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发仍在本端执行
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

var moduleAssemblies = new[] { AiKnowledgeModule.Assembly };
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminAiKnowledgeIndexDispatcher();

builder.Services.AddMudAdminAiEmbedding(builder.Configuration);
builder.Services.AddMudAdminDocuments(builder.Configuration);
// 多模态引用抽取：依赖知识文件写入端口，未装配的执行端保留模块 Null 兜底
builder.Services.AddMudAdminMediaRefs();
// 外部解析器（MinerU/Docling）：仅 Web 宿主与 AiWorker 装配，其他执行端按本地档降级；
// 每次调用按 scene=index 转发到 sys_ai_usage，未装配记录器时自动跳过
builder.Services.AddMudAdminExternalDocumentParsers(ExternalParserUsageBinder.FromServices);

// 执行端组合根；Outbox 中继关闭（Api 独占），未装配端口由 Hosting Null 兜底
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies);

// AI 资产端口：AiKnowledge.Core 读模型依赖；执行端用空种子包
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.Ai.AiAssetSeedBundle.Empty);

builder.Services.AddMudAdminStorage(builder.Configuration);

builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-aiworker");

// ai 切片 = mudadmin-ai/QRTZ_AI_，含知识库索引任务与 AI 自动运行触发器（后者由自定义任务 Cron 驱动）
builder.Services.AddMudAdminSchedulingMulti(builder.Configuration,
    new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Ai",
        [AiKnowledgeJobsModule.Assembly, typeof(AiAgentRunExecutor).Assembly]));

// 启动自检：防止派发丢失 Inbox 幂等（仅查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var host = builder.Build();

// 启动完成标记：AiWorkerDiSmokeTests 以此为判据
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>启动期日志定义（[LoggerMessage] 源生成）</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "AiWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}
