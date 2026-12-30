using System.Reflection;

using Mediator;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using MudAdmin.AI;
using MudAdmin.AI.Automation;
using MudAdmin.Api.AI;
using MudAdmin.Api.AI.Automation;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Push;
using MudAdmin.Api.OperLog;
using MudAdmin.Application;
using MudAdmin.Documents;
using MudAdmin.Domain.System;
using MudAdmin.Hosting.Observability;
using MudAdmin.Install;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.Workflow;
using MudAdmin.Modules.Workflow.AI;
using MudAdmin.Modules.Workflow.Jobs;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Platform.Storage;
using MudAdmin.Platform;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Composition;

/// <summary>
/// Api 宿主服务装配组合根：固定注册顺序并供宿主组合级 DI 测试复用，Program.cs 只保留表示层与 Build。
/// </summary>
public static class ApiCompositionExtensions
{
    public static IServiceCollection AddMudAdminApiComposition(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var moduleAssemblies = new[]
        {
            AiKnowledgeModule.Assembly,
            AiOrchestrationModule.Assembly,
            DemoModule.Assembly,
            DocumentLibraryModule.Assembly,
            WorkflowModule.Assembly
        };

        services.AddMudAdminApplication();

        // Mediator：Handler 生命周期 Scoped，与 FreeSql/用户上下文一致
        // 注册闭包必须显式列出“实际含 Handler 的生产程序集”与“被这些 Handler 消费的通知消息所在程序集”：
        // 留空等于扫描全部引用程序集（含 Jobs/Api），注册面会随引用漂移；
        // 源生成器只为「消息类型本身在扫描集」的通知生成注册与发布代码——消息定义在 Api.Contracts/Domain/SharedKernel
        // 而处理器在 Platform/模块 Core 时，漏列消息程序集会静默短路（发布无消费者且不报错）。
        // 注意：options.Assemblies 只接受编译期 typeof 字面量，故与 MediatorAssemblyMarkers 各写一份，由门禁断言二者一致。
        services.AddMediator(options =>
        {
            options.Assemblies =
            [
                typeof(ApplicationExtensions),                 // MudAdmin.Application
                typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator), // ReadModels 查询处理器
                typeof(PlatformServiceCollectionExtensions),   // MudAdmin.Platform（登录/操作日志/客户端策略通知）
                typeof(MudAdmin.Identity.IdentityServiceCollectionExtensions), // MudAdmin.Identity（入口票据兑换）
                typeof(AiKnowledgeModule),                     // MudAdmin.Modules.AiKnowledge.Core
                typeof(AiOrchestrationModule),                 // MudAdmin.Modules.AiOrchestration.Core（运行叫停命令处理器）
                typeof(DemoModule),                            // MudAdmin.Modules.Demo.Core
                typeof(DocumentLibraryModule),                 // MudAdmin.Modules.DocumentLibrary.Core
                typeof(WorkflowModule),                        // MudAdmin.Modules.Workflow.Core
                typeof(ApiCompositionExtensions),              // 本宿主自有处理器（AI 工具授权/列表）
                // 跨程序集通知的消息程序集：源生成器只登记消息本身在扫描集内的处理器，
                // 漏列会使登录日志、操作日志、客户端策略变更与领域事件观察静默短路。
                typeof(LoginInfoEvent),                        // MudAdmin.Api.Contracts
                typeof(SysClientPolicyChangedEvent),           // MudAdmin.Domain
                typeof(DomainEventObserved)                    // MudAdmin.SharedKernel
            ];
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.GenerateTypesAsInternal = false;
            // Inbox 幂等：通知按 message_id + handler 去重
            options.NotificationPublisherType =
                typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
        });

        services.AddMudAdminAiKnowledgeModule(configuration);
        services.AddMudAdminDemoModule();
        services.AddMudAdminDocumentLibraryModule(configuration);
        services.AddMudAdminWorkflowModule(configuration);
        services.AddMudAdminWorkflowAiTools();
        // 编排模块：注册先于 AddMudAdminAi，其 IAiOrchestrationRunner 实现不会被 AI 适配器内的兜底 TryAdd 覆盖
        services.AddMudAdminAiOrchestrationModule(configuration);

        services.AddMudAdminInfrastructure(configuration, moduleAssemblies);

        services.AddMudAdminStorage(configuration);
        services.AddMudAdminDocuments(configuration);
        // 多模态引用抽取：依赖知识文件写入端口，未装配的执行端保留模块 Null 兜底
        services.AddMudAdminMediaRefs();
        // 外部解析器（MinerU/Docling）：仅 Web 宿主与 AiWorker 装配，其他执行端按本地档降级；
        // 每次调用按 scene=index 转发到 sys_ai_usage，未装配记录器时自动跳过
        services.AddMudAdminExternalDocumentParsers(ExternalParserUsageBinder.FromServices);
        services.AddMudAdminAi(configuration);
        services.AddMudAdminInstall(configuration, environment.ContentRootPath, moduleAssemblies);

        // 管理端模式：只注册执行器元数据，执行交给 JobWorker
        services.AddMudAdminScheduling(configuration,
            typeof(SchedulingExtensions).Assembly, typeof(ApiCompositionExtensions).Assembly,
            AiKnowledgeJobsModule.Assembly, DemoJobsModule.Assembly,
            DocumentLibraryJobsModule.Assembly, WorkflowJobsModule.Assembly,
            typeof(AiAgentRunExecutor).Assembly);

        // 单篇索引执行入口：Job 类型已随调度语义注册，任何形态都必须可解析。
        services.AddMudAdminAiKnowledgeIndexRunner();
        services.AddMudAdminAiKnowledgeOcrProofreadRunner();
        // 单进程形态（Scheduling:ManageOnly=false）下 Api 自行执行任务，才需要索引与校对请求派发服务；
        // 管理端形态由执行端消费，本端不注册，避免与 JobWorker/执行端争抢同一文档的索引租约。
        var schedulingOptions = configuration.GetSection("Scheduling").Get<SchedulingOptions>();
        if (schedulingOptions is { ManageOnly: false })
        {
            services.AddMudAdminAiKnowledgeIndexDispatcher();
            services.AddMudAdminAiKnowledgeOcrProofreadDispatcher();
        }

        // 镜像调度器只读聚合 mudadmin-ai 的任务，本端不执行
        services.AddMudAdminSchedulingMirror(configuration, "mudadmin-ai", "QRTZ_AI_");

        services.AddMudAdminObservability(configuration, "mudadmin-api",
            tracing => tracing.AddAspNetCoreInstrumentation(),
            metrics => metrics.AddAspNetCoreInstrumentation());

        // 模型清单与额度配置的跨实例失效订阅只属于 Web 宿主（执行端不处理 AI 会话/额度解析请求）
        services.AddMudAdminAiModelInvalidation();
        services.AddMudAdminAiQuotaInvalidation();
        services.AddMudAdminAiTools();
        services.AddSingleton<McpToolsetFactory>();
        services.AddSingleton<McpSessionStore>();
        services.Configure<ApiDecryptOptions>(configuration.GetSection("ApiDecrypt"));
        services.AddHttpContextAccessor();
        services.Replace(ServiceDescriptor.Singleton<MudAdmin.Api.Contracts.Context.IClientInfo,
            MudAdmin.Api.Context.HttpClientInfoAccessor>());

        // Message:Enabled=false 时不订阅 Redis、不跑心跳，IPushSessionManager 保持空实现
        services.Configure<PushOptions>(configuration.GetSection("Message"));
        services.AddSingleton<SseSessionManager>();
        services.AddSingleton<LoginWelcomeNotifier>();
        var pushOptions = configuration.GetSection("Message").Get<PushOptions>() ?? new PushOptions();
        if (pushOptions.Enabled)
        {
            services.Replace(ServiceDescriptor.Singleton<MudAdmin.Api.Contracts.Push.IPushSessionManager>(
                sp => sp.GetRequiredService<SseSessionManager>()));
            services.AddSingleton<MudAdmin.Api.Contracts.Caching.IConnectionSwappedHandler>(
                sp => sp.GetRequiredService<SseSessionManager>());
            services.AddHostedService(sp => sp.GetRequiredService<SseSessionManager>());
        }

        services.AddScoped<AiAgentRunEngine>();
        services.AddHostedService<AiAgentRuntime>();

        // Push 运行态回收：仅 Ai:Push:Enabled=true 时常驻，周期归位超时未续租的 turn 运行行
        var pushRuntimeOptions = configuration.GetSection($"{AiOptions.SectionName}:Push")
            .Get<AiPushRuntimeOptions>() ?? new AiPushRuntimeOptions();
        if (pushRuntimeOptions.Enabled)
        {
            services.AddHostedService<MudAdmin.Api.AI.Runtime.AiPushTurnMaintenanceService>();
        }

        // 操作日志异步派发：中间件入队、后台服务在独立作用域落库，避免日志写库阻塞请求完成。
        services.AddSingleton<IOperLogDispatcher, OperLogDispatcher>();
        services.AddHostedService<OperLogDispatchService>();

        return services;
    }

    /// <summary>
    /// Mediator 注册闭包的标记类型清单（与上面 <c>options.Assemblies</c> 逐项对应，仅用于门禁反射比对）。
    /// 不能直接作为 <c>options.Assemblies</c> 实参：源生成器只接受编译期 typeof 字面量。
    /// 语义与 <see cref="moduleAssemblies"/> 不同：后者是持久化/安装聚合用的模块程序集（含无 Handler 的模块），
    /// 本清单只声明 Mediator 扫描面，新增 Handler 所在程序集必须同步此处与 <c>options.Assemblies</c>；
    /// 跨程序集通知还需登记消息类型所在的契约/领域/共享程序集。
    /// </summary>
    public static readonly Type[] MediatorAssemblyMarkers =
    [
        typeof(ApplicationExtensions),
        typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator),
        typeof(PlatformServiceCollectionExtensions),
        typeof(MudAdmin.Identity.IdentityServiceCollectionExtensions),
        typeof(AiKnowledgeModule),
        typeof(AiOrchestrationModule),
        typeof(DemoModule),
        typeof(DocumentLibraryModule),
        typeof(WorkflowModule),
        typeof(ApiCompositionExtensions),
        typeof(LoginInfoEvent),
        typeof(SysClientPolicyChangedEvent),
        typeof(DomainEventObserved)
    ];
}
