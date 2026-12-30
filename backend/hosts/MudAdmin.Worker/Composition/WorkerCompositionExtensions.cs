using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.AI;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.System;
using MudAdmin.Documents;
using MudAdmin.Hosting;
using MudAdmin.Hosting.Observability;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Modules.DocumentLibrary;
using MudAdmin.Modules.Workflow;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Worker.Composition;

/// <summary>
/// 合并执行端服务装配组合根：固定注册顺序并供宿主复用，Program.cs 只保留配置、自检与 Build。
/// </summary>
public static class WorkerCompositionExtensions
{
    public static IServiceCollection AddMudAdminWorkerComposition(this IServiceCollection services,
        IConfiguration configuration, params JobSchedulerRuntime[] executorRuntimes)
    {
        var moduleAssemblies = new[]
        {
            DocumentLibraryModule.Assembly,
            WorkflowModule.Assembly,
            AiKnowledgeModule.Assembly
        };

        // 执行端不扫描 Application 校验器；Mediator 程序集需编译期常量，故逐个列出
        services.AddMudAdminApplication(registerValidators: false);
        services.AddMediator(options =>
        {
            options.Assemblies =
            [
                typeof(WorkflowModule),
                typeof(DocumentLibraryModule),
                typeof(AiKnowledgeModule),
                // 跨程序集通知的消息程序集：源生成器只登记消息本身在扫描集内的处理器，
                // 漏列会让工作流触发器（DomainEventObserved）与知识库导入请求静默短路。
                typeof(DomainEventObserved),
                typeof(DocumentImportToKnowledgeRequestedEvent)
            ];
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.GenerateTypesAsInternal = false;
            // Inbox 幂等：提交后立即派发仍在本端执行
            options.NotificationPublisherType =
                typeof(MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher);
        });

        services.AddMudAdminDocumentLibraryModule(configuration);
        services.AddMudAdminWorkflowModule(configuration);
        // 文档读者由模块内部装配（TryAddScoped 幂等），宿主不再重复注册
        services.AddMudAdminAiKnowledgeModule(configuration);
        // 事件驱动索引派发：即时消费上传/导入/重跑产生的索引请求，Job 降为兜底
        services.AddMudAdminAiKnowledgeIndexDispatcher();
        // 事件驱动校对增量派发：即时消费发布/恢复机器结果请求，Job 降为兜底
        services.AddMudAdminAiKnowledgeOcrProofreadDispatcher();
        services.AddMudAdminAiEmbedding(configuration);
        // 知识模块恒注册检索管线，执行端构建期容器校验同样要求判定头可解析
        services.AddMudAdminAiDecisionHead(configuration);
        services.AddMudAdminDocuments(configuration);
        // 外部解析器（MinerU/Docling）与多模态引用抽取：索引执行可能落在本宿主，
        // 缺任一件都会静默回落本地引擎/丢失媒体引用，必须与 Api、AiWorker 保持同一装配面。
        services.AddMudAdminMediaRefs();
        services.AddMudAdminExternalDocumentParsers(ExternalParserUsageBinder.FromServices);

        // 执行端组合根；Outbox 中继关闭（Api 独占）
        services.AddMudAdminWorkerInfrastructure(configuration, moduleAssemblies);

        // AI 资产端口：回收任务/索引读模型依赖；执行端用空种子包
        services.AddMudAdminAiAssets(AiAssetSeedBundle.Empty);
        services.AddMudAdminStorage(configuration);
        // 技能回收执行器直连回收服务（不经 Mediator）：依赖 AI 资产仓储与对象存储端口，须在本装配之后注册
        services.AddScoped<AiSkillStorageRecycler>();
        services.AddMudAdminObservability(configuration, "mudadmin-worker");
        services.AddMudAdminSchedulingMulti(configuration, executorRuntimes);

        return services;
    }
}
