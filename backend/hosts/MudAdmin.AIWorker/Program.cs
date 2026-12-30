using MudAdmin.AI;
using MudAdmin.AI.Automation;
using MudAdmin.Application;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents;
using MudAdmin.Hosting.Composition;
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

// AI 索引执行端：装配嵌入/视觉转录与文档抽取，只注册 AiKnowledge.Core
// SchedulerName/TablePrefix = mudadmin-ai / QRTZ_AI_，与 JobWorker 物理隔离
ConsoleEncoding.EnsureUtf8();
var builder = Host.CreateApplicationBuilder(args);

// 配置加载顺序与 Api/JobWorker 一致（同一份 ConfigFileExtensions）
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

builder.AddMudAdminSerilogLogging("aiworker");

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

// 中继角色自检：Outbox:Relay:Mode 非法取值直接拒绝启动（矩阵与覆盖由架构门禁核对）
builder.Configuration.ValidateOutboxRelayMode();

builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    // Mediator 注册面白名单：只登记 AiKnowledge.Core
    // 跨程序集通知的消息程序集：源生成器只登记消息本身在扫描集内的处理器，漏列会让知识库导入请求静默短路。
    options.Assemblies = [typeof(AiKnowledgeModule), typeof(DocumentImportToKnowledgeRequestedEvent)];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发仍在本端执行
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

var moduleAssemblies = new[] { AiKnowledgeModule.Assembly };
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminAiKnowledgeIndexDispatcher();
// 校对增量计算与 AI 索引同属一类工作负载：执行端恒注册派发服务
builder.Services.AddMudAdminAiKnowledgeOcrProofreadDispatcher();

builder.Services.AddMudAdminAiEmbedding(builder.Configuration);
// 知识模块恒注册检索管线，执行端构建期容器校验同样要求判定头可解析
builder.Services.AddMudAdminAiDecisionHead(builder.Configuration);
builder.Services.AddMudAdminDocuments(builder.Configuration);
// 多模态引用抽取：依赖知识文件写入端口，未装配的执行端保留模块 Null 兜底
builder.Services.AddMudAdminMediaRefs();
// 外部解析器（MinerU/Docling）：仅 Web 宿主与 AiWorker 装配，其他执行端按本地档降级；
// 每次调用按 scene=index 转发到 sys_ai_usage，未装配记录器时自动跳过
builder.Services.AddMudAdminExternalDocumentParsers(ExternalParserUsageBinder.FromServices);

// 执行端组合根；Outbox 中继关闭（Api 独占），未装配端口由 Hosting Null 兜底
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies);

// AI 资产端口：AiKnowledge.Core 读模型依赖；执行端用空种子包
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.AI.AiAssetSeedBundle.Empty);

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

// Inbox 稳定键自检：本端注册的全部处理器须标注 [InboxHandler] 或 [SkipInbox]
builder.Services.ValidateInboxHandlerKeys();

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
