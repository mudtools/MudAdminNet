using System.Globalization;

using MudAdmin.Application;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Infrastructure.Observability;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.Workflow;
using MudAdmin.Modules.Workflow.Jobs;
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

// 后台任务宿主：使用执行端组合根（Infrastructure.Hosting），不加载 Identity / Platform 其余能力 /
// Documents / Ai 适配器（缺失端口由 Hosting 的 Null 兜底，调用即抛“当前宿主未启用”）。
// Quartz 调度器/执行器/自研语义（重试/广播/分片/MapReduce）在此装配（docs/需求说明-01-系统基础设施.md）。
// Outbox 中继：执行端不注册（白名单收窄后由 Api 独占中继）；提交后立即派发不受影响。
var builder = Host.CreateApplicationBuilder(args);

// —— 配置加载顺序与 Api 完全一致（同一份 ConfigFileExtensions，杜绝双宿主分叉）：
//    公共配置 → 共享环境覆盖（可选） → appsettings.json → appsettings.{Env}.json → appsettings.Install.json → 环境变量 ——
// 执行端必须能读到安装向导写入的连接串，否则"只通过向导配置连接"时任务无法执行。
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

// 日志装配与 Api 完全同构：控制台 + 按天滚动文件 + 独立 error 文件（重启不丢历史）
// HostApplicationBuilder 无 .Host，经 Services.AddSerilog 装配（Serilog.Extensions.Hosting）
// sink 与保留期由代码固定（仓库不含 Serilog 节），级别由 Logging:LogLevel 经 LoggingLevelBridge 映射
// 到 Serilog（SerilogLoggerFactory 会顶替 ILoggerFactory 且不读 MEL 过滤，必须显式桥接）。
// TraceIdEnricher：全部日志事件关联 Activity.Current.TraceId（与 OTel trace 互查）
builder.Services.AddSerilog((services, cfg) =>
{
    LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
    cfg.Enrich.FromLogContext()
        .Enrich.With<TraceIdEnricher>()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File("logs/worker-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        .WriteTo.File("logs/worker-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30);
});

// 容器门禁：与 Api 对齐（构建期全量校验 + 作用域校验，docs/需求说明-01-系统基础设施.md）
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
}));

// 跨键一致性自检：与 Api 同一套规则（告警 + 拒绝启动两级）
ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "worker");

// 执行端不扫描 Application 校验器：AiAgentPublishValidator 等依赖 AI 资产端口，
// 而本端只执行 Workflow / DocumentLibrary 用例（其校验器由各自模块装配）。
builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    // 注册面白名单：执行端只登记本端任务会用到的模块（其余模块/应用层 Handler 不进容器）。
    // 引用面与注册面分别治理：模块三拆后引用面只含 Workflow/DocumentLibrary 的 Core+Jobs，
    // AiKnowledge 仅引 Core 的文档中心只读适配器（见下方 AddMudAdminAiKnowledgeDocumentReaders）。
    // 已逐个核实：Workflow / DocumentLibrary 核心代码的 Send 目标均定义在各自模块内；
    // 平台执行器不发 Mediator 消息；OperLogEvent 仅由 Api 中间件与 Demo 发布（Demo 不入白名单）。
    // Mediator 3.0.2 的 AssemblyReference 只接受 System.Type（隐式转换取 type.Assembly）；
    // 集合表达式按目标元素类型逐个转换（数组会先推断为 Type[] 再整体转换，不成立）
    options.Assemblies =
    [
        typeof(WorkflowModule),
        typeof(DocumentLibraryModule)
    ];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发（FreeSqlUnitOfWork）仍在本端执行，需该发布器登记收件箱
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

// 业务模块（可裁剪）：本端只装配白名单内的两个模块；Worker 无 MVC，不需要 ApplicationPart。
// 引用面为 Core + Jobs（模块三拆），不再引用 Api 程序集。
var moduleAssemblies = new[]
{
    DocumentLibraryModule.Assembly,
    WorkflowModule.Assembly
};
builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);

// 文档中心跨模块只读适配器的 AiKnowledge 侧实现（只依赖 IFreeSql，不拖入 Ai/Documents）：
// 回收站清理任务必须真实判断知识库引用，Null 兜底会误删被引用文档或让任务必失败。
// 只装配只读适配器：导入授权器依赖 IAiKnowledgeAccessGuard（Web 用户操作链路），
// 由 Hosting 的 Null 兜底；AiKnowledge 的 Handler 不进 Mediator 白名单、其 Job 也不注册。
builder.Services.AddMudAdminAiKnowledgeDocumentReaders();

// 执行端组合根：持久化 / 缓存 / 权限内核 / 字段加密 / 端口兜底；Outbox 中继关闭（Api 独占）
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies);

// AI 资产持久化端口：技能包回收任务（SkillPackageRecycleJob，位于平台调度程序集）需解析
// ISysAiSkillPackageRepository；执行端不参与安装期补种，使用空种子包（docs/需求说明-01-系统基础设施.md §9.5.2）
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.Ai.AiAssetSeedBundle.Empty);

// 对象存储真实实现：回收站清理任务链路依赖 IOssProviderResolver / IDocumentFileStore /
// ITranslationCacheInvalidator（docs/需求说明-01-系统基础设施.md §6.1-F1）
builder.Services.AddMudAdminStorage(builder.Configuration);

// 可观测（docs/需求说明-01-系统基础设施.md）：与 Api 共用同一套 Activity/Meter；Worker 无 MVC，不含 ASP.NET Core 埋点
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-jobworker");

// 调度：统一走合并执行端的单切片装配（AddMudAdminSchedulingMulti），与 MudAdmin.Worker 完全同构；
// job 切片 = mudadmin/QRTZ_，执行器程序集含平台清理任务 + 文档/工作流 Jobs（平台清理 Job 只归属本切片）。
builder.Services.AddMudAdminSchedulingMulti(builder.Configuration,
    new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Job",
    [
        typeof(SchedulingExtensions).Assembly, typeof(Program).Assembly,
        DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly
    ]));

// 启动自检：与 Api 保持一致，防止 Worker 侧派发丢失 Inbox 幂等（仅检查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var host = builder.Build();

// 启动完成标记：容器校验与全部 IHostedService 启动均已通过（JobWorkerDiSmokeTests 以此为判据）
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>启动期日志定义（顶层语句无法声明 partial 方法，故用独立静态类；[LoggerMessage] 源生成，零分配）。</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "JobWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}
