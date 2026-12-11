using System.Globalization;

using MudAdmin.Ai;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Infrastructure.Observability;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Scheduling;
using MudAdmin.Platform.Storage;

using Serilog;
using Serilog.Events;

// AI 索引执行端：装配 AI 嵌入/视觉转录与文档抽取链路，只注册 AiKnowledge.Core 的 Mediator 消费者，
// 执行 3 个知识库索引任务（docs/design/JobWorker执行端拆分方案 §9.5.2）。
// 与 JobWorker 使用不同 SchedulerName/TablePrefix（mudadmin-ai / QRTZ_AI_），避免共享 AdoJobStore 时互抢触发器。
// Outbox 中继：执行端不注册（由 Api 独占中继）；提交后立即派发不受影响。
var builder = Host.CreateApplicationBuilder(args);

// —— 配置加载顺序与 Api/JobWorker 完全一致（同一份 ConfigFileExtensions，杜绝多宿主分叉）：
//    公共配置 → appsettings.json → appsettings.{Env}.json → appsettings.Install.json → 环境变量 ——
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetValue<string>("Install:ConfigFile"));

// 日志装配与 Api/JobWorker 同构：控制台 + 按天滚动文件 + 独立 error 文件（重启不丢历史）
// 日志文件名区分执行端，便于分文件排查（docs/design/JobWorker执行端拆分方案 §6.1-F4）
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

builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    // 注册面白名单：只登记本端任务会用到的 AiKnowledge.Core（其余模块/应用层 Handler 不进容器）。
    // Mediator 3.0.2 的 AssemblyReference 只接受 System.Type（隐式转换取 type.Assembly）。
    options.Assemblies = [typeof(AiKnowledgeModule)];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发（FreeSqlUnitOfWork）仍在本端执行，需该发布器登记收件箱
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

// 业务模块（可裁剪）：本端只装配 AiKnowledge；无 MVC，不需要 ApplicationPart。
var moduleAssemblies = new[] { AiKnowledgeModule.Assembly };
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);

// AI 重能力：索引期 LLM/Embedding/视觉转录 + 配额（docs/design/JobWorker执行端拆分方案 §4.1）
builder.Services.AddMudAdminAiEmbedding(builder.Configuration);
// 文档抽取能力：OCR / 版面 / 页面渲染 / 文本抽取（索引读原文与解析）
builder.Services.AddMudAdminDocuments(builder.Configuration);

// 执行端组合根：持久化 / 缓存 / 权限内核 / 字段加密 / 端口兜底；Outbox 中继关闭（Api 独占）
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies);

// AI 资产持久化端口（IAiAgentKnowledgeStore 等）：AiKnowledge.Core 的读模型/命令直接依赖，
// Web 侧由 Infrastructure 组合根注册，执行端用空种子包自持，不引入安装期种子声明
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.Ai.AiAssetSeedBundle.Empty);

// 文档中心导入门禁：真实实现在 DocumentLibrary.Core（本端不装配该模块），索引链路只读不导入，
// 用不可得占位避免容器校验失败（与 Hosting 对 Authorizer/TextExtractor 的兜底同思路）
builder.Services.AddScoped<IDocumentKnowledgeImportGuard, UnavailableDocumentKnowledgeImportGuard>();
// 原文下载越权校验端口：真实实现属 DocumentLibrary.Core（本端不装配），
// 无登录上下文时与真实实现一样返回空集；索引任务走自身授权链，不经此端口
builder.Services.AddScoped<IDocumentDownloadAccessReader, UnavailableDocumentDownloadAccessReader>();

// 对象存储真实实现：索引读原文件（IStoredFileReader 真实实现）
builder.Services.AddMudAdminStorage(builder.Configuration);

// 可观测：与 Api/JobWorker 共用同一套 Activity/Meter；本端无 MVC，不含 ASP.NET Core 埋点
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-aiworker");

// 调度：Quartz 宿主（AdoJobStore 按 Scheduling:UseAdoStore 配置切换）+ 执行器注册 + 广播/分片/MapReduce。
// 执行器程序集显式传入：只注册 AiKnowledge 的 3 个索引任务，不传平台程序集（平台 5 个清理任务只属 JobWorker）。
builder.Services.AddMudAdminScheduling(builder.Configuration, AiKnowledgeJobsModule.Assembly);

// 启动自检：与 Api/JobWorker 保持一致，防止派发丢失 Inbox 幂等（仅检查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

var host = builder.Build();

// 启动完成标记：容器校验与全部 IHostedService 启动均已通过（AiWorkerDiSmokeTests 以此为判据）
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>
/// 文档中心向知识库导入事件的并发门禁占位：AiWorker 不接收导入事件（索引任务只读原文），
/// 统一返回「不可加锁」使误入的导入调用快速失败而非静默并发。
/// </summary>
internal sealed class UnavailableDocumentKnowledgeImportGuard : IDocumentKnowledgeImportGuard
{
    public Task<bool> LockAvailableAsync(long documentId, CancellationToken ct = default)
        => Task.FromResult(false);
}

/// <summary>
/// 原文下载能力端口占位：执行端无登录用户，真实实现（DocumentLibrary.Core）同样返回空集；
/// 索引任务的可读性由 AiKnowledge 自身授权链判定，不依赖此端口。
/// </summary>
internal sealed class UnavailableDocumentDownloadAccessReader : IDocumentDownloadAccessReader
{
    public Task<IReadOnlySet<long>> GetDownloadableIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
}

/// <summary>启动期日志定义（顶层语句无法声明 partial 方法，故用独立静态类；[LoggerMessage] 源生成，零分配）。</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "AiWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}
