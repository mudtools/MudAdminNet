using MudAdmin.Application;
using MudAdmin.Application.System.AiSkills;
using MudAdmin.Hosting.Composition;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting;
using MudAdmin.Hosting.Observability;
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
using MudAdmin.SharedKernel.Domain;

// 执行端组合根：不加载 Identity / Documents / Ai（缺失端口由 Hosting Null 兜底）；Outbox 中继由 Api 独占
ConsoleEncoding.EnsureUtf8();
var builder = Host.CreateApplicationBuilder(args);

// 配置加载顺序与 Api 一致（同一份 ConfigFileExtensions）
builder.Configuration.AddMudAdminSharedConfiguration(builder.Environment.ContentRootPath,
    builder.Environment.EnvironmentName);
builder.Configuration.AddMudAdminInstallConfiguration(builder.Environment.ContentRootPath,
    builder.Configuration.GetInstallConfigFileOverride());

// Serilog：sink 与保留期由共享装配固定；级别经 LoggingLevelBridge 从 Logging:LogLevel 映射
builder.AddMudAdminSerilogLogging("worker");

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

// 中继角色自检：Outbox:Relay:Mode 非法取值直接拒绝启动（矩阵与覆盖由架构门禁核对）
builder.Configuration.ValidateOutboxRelayMode();

// 执行端不扫描 Application 校验器（依赖 AI 资产端口的校验器不可用）
builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    // Mediator 注册面白名单：只登记本端任务用到的模块
    // AssemblyReference 只接受 Type，集合表达式需逐个转换（数组推断为 Type[] 会转换失败）
    // DomainEventObserved 定义在 SharedKernel：消息不入扫描集时源生成器不登记 WorkflowTriggerEventObserver，
    // 中继若切到 Failover 会静默丢触发器投递。
    options.Assemblies =
    [
        typeof(WorkflowModule),
        typeof(DocumentLibraryModule),
        typeof(DomainEventObserved)
    ];
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    // Inbox 幂等：提交后立即派发仍在本端执行
    options.NotificationPublisherType = typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
});

var moduleAssemblies = new[]
{
    DocumentLibraryModule.Assembly,
    WorkflowModule.Assembly
};
builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);

// 回收站清理必须真实判断知识库引用：只装配只读适配器，导入授权走 Hosting Null 兜底
builder.Services.AddMudAdminAiKnowledgeDocumentReaders();

// 执行端组合根；Outbox 中继关闭（Api 独占）
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration, moduleAssemblies);

// AI 资产端口：技能回收任务依赖；执行端不参与安装期补种，用空种子包
builder.Services.AddMudAdminAiAssets(MudAdmin.Api.Contracts.Ai.AiAssetSeedBundle.Empty);

// 技能回收执行器直连回收服务（不经 Mediator）：依赖 AI 资产仓储与对象存储端口，须在本装配之后注册
builder.Services.AddScoped<AiSkillStorageRecycler>();

builder.Services.AddMudAdminStorage(builder.Configuration);

builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-jobworker");

// job 切片 = mudadmin/QRTZ_；平台清理 Job 只归属本切片
builder.Services.AddMudAdminSchedulingMulti(builder.Configuration,
    new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Job",
    [
        typeof(SchedulingExtensions).Assembly, typeof(Program).Assembly,
        DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly
    ]));

// 启动自检：防止 Worker 侧丢失 Inbox 幂等（仅查注册，不实例化数据库依赖）
if (!builder.Services.Any(d =>
        d.ServiceType == typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher)))
{
    throw new InvalidOperationException(
        "Outbox 幂等未启用：AddMediator 必须设置 NotificationPublisherType = typeof(IdempotentNotificationPublisher)。");
}

// Inbox 稳定键自检：本端注册的全部处理器须标注 [InboxHandler] 或 [SkipInbox]
builder.Services.ValidateInboxHandlerKeys();

var host = builder.Build();

// 启动完成标记：JobWorkerDiSmokeTests 以此为判据
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = host.Services.GetRequiredService<ILogger<Program>>();
lifetime.ApplicationStarted.Register(() => StartupLog.HostStarted(startupLogger));

host.Run();

/// <summary>启动期日志定义（[LoggerMessage] 源生成）</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "JobWorker 宿主启动完成")]
    public static partial void HostStarted(Microsoft.Extensions.Logging.ILogger logger);
}
