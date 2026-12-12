using System.Globalization;
using System.Reflection;

using MudAdmin.Ai;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Infrastructure.Observability;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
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

// 合并执行端：固定装配 Job 切片（系统清理/工作流/文档）与 Ai 切片（AI 知识库索引）两套调度器，
// 进程内保留两套物理隔离的具名调度器（mudadmin/QRTZ_ + mudadmin-ai/QRTZ_AI_）；任务清单来自
// appsettings.Shared.json 的 SchedulingSlices，本宿主不抄清单、也不提供"只跑单切片"的配置开关
// （单切片部署请用瘦宿主 MudAdmin.JobWorker / MudAdmin.AiWorker）。
// 调度器拓扑、QRTZ 表集、执行器白名单、心跳角色与「分开部署」完全一致——对管理端镜像/聚合、运维页零感知。
// 分开部署时继续使用 MudAdmin.JobWorker / MudAdmin.AiWorker 两个瘦宿主，本宿主只在「合并部署」形态使用
// （docs/需求说明-01-系统基础设施.md §9.5.3）。
var builder = Host.CreateApplicationBuilder(args);

// —— 配置加载顺序与 Api/JobWorker/AiWorker 完全一致（同一份 ConfigFileExtensions，杜绝多宿主分叉）——
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

// 日志装配与其余宿主同构：控制台 + 按天滚动文件 + 独立 error 文件（合并宿主单独文件名便于区分形态）
builder.Services.AddSerilog((services, cfg) =>
{
    LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
    cfg.Enrich.FromLogContext()
        .Enrich.With<TraceIdEnricher>()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
        .WriteTo.File("logs/worker-merged-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        .WriteTo.File("logs/worker-merged-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30);
});

// 容器门禁：与 Api/Worker 对齐（构建期全量校验 + 作用域校验）
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
}));

// 跨键一致性自检：与其余宿主同一套规则（告警 + 拒绝启动两级）
ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "worker");

// 执行端不扫描 Application 校验器：合并宿主的校验器由各模块自身装配。
// 合并宿主固定全量（Job + Ai 两切片）——单角色部署请用瘦宿主 MudAdmin.JobWorker / MudAdmin.AiWorker；
// Mediator 源生成器要求 options.Assemblies 为编译期常量，故此处直接列出三个模块程序集。
builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    options.Assemblies = [typeof(WorkflowModule), typeof(DocumentLibraryModule), typeof(AiKnowledgeModule)];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发仍在本端执行，需该发布器登记收件箱
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

// —— 业务模块与能力装配（引用面 = JobWorker + AiWorker 并集）——
var moduleAssemblies = new List<Assembly>
{
    DocumentLibraryModule.Assembly,
    WorkflowModule.Assembly,
    AiKnowledgeModule.Assembly
};

// job 切片模块：工作流 / 文档中心（含回收站清理判断知识库引用的只读适配器）
builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);
builder.Services.AddMudAdminAiKnowledgeDocumentReaders();

// ai 切片模块与能力：知识库索引 + AI 重能力（LLM/Embedding/视觉转录）+ 文档抽取（OCR/版面/渲染）
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminAiEmbedding(builder.Configuration);
builder.Services.AddMudAdminDocuments(builder.Configuration);

// 两套物理隔离的调度切片：job（mudadmin/QRTZ_，平台清理 + 工作流 + 文档）/ ai（mudadmin-ai/QRTZ_AI_，知识库 3 任务）
var executorRuntimes = new List<JobSchedulerRuntime>
{
    new("Scheduling", "SchedulingSlices:Job",
    [
        typeof(SchedulingExtensions).Assembly, typeof(Program).Assembly,
        DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly
    ]),
    new("SchedulingAi", "SchedulingSlices:Ai", [AiKnowledgeJobsModule.Assembly])
};

// 执行端组合根：持久化 / 缓存 / 权限内核 / 字段加密 / 端口兜底；Outbox 中继关闭（Api 独占）
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies.ToArray());

// AI 资产持久化端口：技能包回收任务 / 知识库索引读模型依赖；执行端用空种子包（不参与安装期补种）
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.Ai.AiAssetSeedBundle.Empty);

// 对象存储真实实现：回收站清理 / 索引读原文件依赖
builder.Services.AddMudAdminStorage(builder.Configuration);

// 可观测：与其余宿主共用同一套 Activity/Meter；本端无 MVC，不含 ASP.NET Core 埋点
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-worker");

// 调度：合并执行端装配——一个进程内多套具名调度器（每切片一套），互不抢触发器/表集
builder.Services.AddMudAdminSchedulingMulti(builder.Configuration, executorRuntimes.ToArray());

// 启动自检：与其余宿主保持一致，防止派发丢失 Inbox 幂等（仅检查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var host = builder.Build();

// 启动完成标记：容器校验与全部 IHostedService 启动均已通过（MergedWorkerDiSmokeTests 以此为判据）
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>启动期日志定义（顶层语句无法声明 partial 方法，故用独立静态类；[LoggerMessage] 源生成）。</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "MergedWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}