using System.Globalization;
using System.Reflection;

using MudAdmin.AI;
using MudAdmin.AI.Automation;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Hosting.Composition;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting;
using MudAdmin.Hosting.Observability;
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
using MudAdmin.Worker.Composition;

using Serilog;
using Serilog.Events;

// 合并执行端：一个进程内跑 job / ai 两套物理隔离的具名调度器（QRTZ_ / QRTZ_AI_）
// 任务清单来自 appsettings.Shared.json 的 SchedulingSlices；单切片部署请用瘦宿主 JobWorker / AiWorker
ConsoleEncoding.EnsureUtf8();
var builder = Host.CreateApplicationBuilder(args);

// 配置加载顺序与其余宿主一致（同一份 ConfigFileExtensions）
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
        .WriteTo.File("logs/worker-merged-.log", formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
        .WriteTo.File("logs/worker-merged-error-.log",
            restrictedToMinimumLevel: LogEventLevel.Error,
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30);
});

// 容器门禁：构建期 + 作用域校验
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
}));

// 跨键一致性自检：告警 + 拒绝启动两级
ConfigConsistencyValidator.ValidateOrThrow(
    builder.Configuration,
    builder.Environment.EnvironmentName,
    warning => Console.WriteLine($"[配置自检] {warning}"),
    hostRole: "worker");

var executorRuntimes = new List<JobSchedulerRuntime>
{
    new("Scheduling", "SchedulingSlices:Job",
    [
        typeof(SchedulingExtensions).Assembly, typeof(Program).Assembly,
        DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly
    ]),
    new("SchedulingAi", "SchedulingSlices:Ai",
        [AiKnowledgeJobsModule.Assembly, typeof(AiAgentRunExecutor).Assembly])
};

// 服务装配组合根：模块 → AI 检索/文档 → 基础设施 → 存储与调度（顺序固定）
builder.Services.AddMudAdminWorkerComposition(builder.Configuration, executorRuntimes.ToArray());

// 启动自检：防止派发丢失 Inbox 幂等（仅查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

// 生命周期不变量自检：发布器 Scoped、重连处理器 Singleton（违反即拒绝启动）
builder.Services.ValidateDiInvariants();

var host = builder.Build();

// 启动完成标记：MergedWorkerDiSmokeTests 以此为判据
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>启动期日志定义（[LoggerMessage] 源生成）</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "MergedWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}