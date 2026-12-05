using System.Globalization;

using MudAdmin.Application;
using MudAdmin.Ai;
using MudAdmin.Documents;
using MudAdmin.Infrastructure;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Infrastructure.Observability;
using MudAdmin.Platform.Scheduling;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.Workflow;

using Serilog;
using Serilog.Events;

// 后台任务宿主：与 Api 共用同一套应用层/基础设施装配（Composition Root 对齐）。
// Quartz 调度器/执行器/自研语义（重试/广播/分片/MapReduce）在此装配（docs/需求说明-01-系统基础设施.md）。
var builder = Host.CreateApplicationBuilder(args);

// —— 配置加载顺序与 Api 完全一致（同一份 ConfigFileExtensions，杜绝双宿主分叉）：
//    公共配置 → appsettings.json → appsettings.{Env}.json → appsettings.Install.json → 环境变量 ——
// 执行端必须能读到安装向导写入的连接串，否则"只通过向导配置连接"时任务无法执行。
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetValue<string>("Install:ConfigFile"));

// 日志装配与 Api 完全同构：控制台 + 按天滚动文件 + 独立 error 文件（重启不丢历史）
// HostApplicationBuilder 无 .Host，经 Services.AddSerilog 装配（Serilog.Extensions.Hosting）
// sink 与保留期由代码固定（仓库不含 Serilog 节），级别由 Logging:LogLevel 经 MEL 过滤器控制。
// TraceIdEnricher：全部日志事件关联 Activity.Current.TraceId（与 OTel trace 互查）
builder.Services.AddSerilog((_, cfg) => cfg
    .Enrich.FromLogContext()
    .Enrich.With<TraceIdEnricher>()
    .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
    .WriteTo.File("logs/worker-.log", formatProvider: CultureInfo.InvariantCulture,
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
    .WriteTo.File("logs/worker-error-.log",
        restrictedToMinimumLevel: LogEventLevel.Error,
        formatProvider: CultureInfo.InvariantCulture,
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30));

// 容器门禁：与 Api 对齐（构建期全量校验 + 作用域校验，docs/需求说明-01-系统基础设施.md）
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
}));

// 密钥治理（docs/需求说明-01-系统基础设施.md）：执行端不持有 JWT 签发密钥，故不强制 Jwt；示例 Redis/DB 口令同样拒绝
MudAdmin.Identity.Security.SecretGovernance.ValidateOrThrow(
    builder.Environment.EnvironmentName,
    builder.Configuration,
    requireJwt: false);

// 跨键一致性自检：与 Api 同一套规则（告警 + 拒绝启动两级）
MudAdmin.Infrastructure.Configuration.ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "worker");

builder.Services.AddMudAdminAiEmbedding(builder.Configuration);
builder.Services.AddMudAdminDocuments(builder.Configuration);
builder.Services.AddMudAdminApplication();
builder.Services.AddMediator(options =>
{
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：与 Api 保持一致；Outbox 中继在 Worker 侧执行时需要该发布器
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

// 业务模块（可裁剪）：与 Api 同一清单语义；Worker 无 MVC，不需要 ApplicationPart
var moduleAssemblies = new[]
{
    AiKnowledgeModule.Assembly,
    DemoModule.Assembly,
    DocumentLibraryModule.Assembly,
    WorkflowModule.Assembly
};
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminDemoModule();
builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);
builder.Services.AddMudAdminInfrastructure(builder.Configuration, moduleAssemblies);

// 可观测（docs/需求说明-01-系统基础设施.md）：与 Api 共用同一套 Activity/Meter；Worker 无 MVC，不含 ASP.NET Core 埋点
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-jobworker");

// 调度：Quartz 宿主（AdoJobStore 按 Scheduling:UseAdoStore 配置切换）+ 执行器注册 + 广播/分片/MapReduce
// 执行器来自模块程序集（Jobs 目录）与宿主自定义程序集；Infrastructure 程序集由装配内部默认追加。
builder.Services.AddMudAdminScheduling(builder.Configuration, [typeof(Program).Assembly, .. moduleAssemblies]);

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
