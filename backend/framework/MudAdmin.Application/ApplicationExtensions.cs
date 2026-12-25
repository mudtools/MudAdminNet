using FluentValidation;

using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Application.Ai;
using MudAdmin.Application.Behaviors;
using MudAdmin.Application.Ai.Ports;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.System;

namespace MudAdmin.Application;

/// <summary>
/// 应用层装配（宿主在 AddMediator(Scoped) 前调用）：
/// FluentValidation（用例级校验）+ 管道 Behaviors（Transaction 等）。
/// 注意：Mediator 容器注册由宿主调用（SourceGenerator 只装在 Api/Worker，docs/需求说明-01-系统基础设施.md）。
/// </summary>
public static class ApplicationExtensions
{
    /// <param name="registerValidators">
    /// 是否扫描并注册本程序集的用例校验器。执行端（JobWorker）只执行 Workflow / DocumentLibrary
    /// 的用例，Application 的校验器（如 AiAgentPublishValidator）依赖 AI 资产端口，
    /// 执行端应传 false，避免为这些永不执行的校验长期维护 Null 兜底（docs/需求说明-01-系统基础设施.md）。
    /// </param>
    public static IServiceCollection AddMudAdminApplication(this IServiceCollection services,
        bool registerValidators = true)
    {
        // 用例级校验：Handler 前执行（管道顺序 Validation → Transaction → Handler；先注册者为外层）
        if (registerValidators)
        {
            services.AddValidatorsFromAssembly(typeof(ApplicationExtensions).Assembly);
            services.AddScoped<System.AiAgentPublish.AiAgentPublishContextLoader>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.PromptPublishRule>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.ModelPublishRule>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.KnowledgePublishRule>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.McpPublishRule>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.SubAgentPublishRule>();
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule, System.AiAgentPublish.SkillPublishRule>();
            // graph 模式发布体检：经契约端口复用编排模块唯一编译器（缺实现即阻断，不降级放行）
            services.AddScoped<System.AiAgentPublish.IAiAgentPublishRule,
                System.AiAgentPublish.OrchestrationPublishRule>();
            services.AddScoped(static provider => new System.AiAsset.AiAgentPublishValidator(
                provider.GetRequiredService<System.AiAgentPublish.AiAgentPublishContextLoader>(),
                provider.GetRequiredService<IEnumerable<System.AiAgentPublish.IAiAgentPublishRule>>()));
        }

        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<IKnowledgeFileWriter, KnowledgeFileWriter>();
        services.AddScoped<IDocumentFileStore, DocumentFileStore>();
        services.AddScoped<AiSkillPackageStore>();
        // AI 适配器只依赖端口，不直接依赖应用层具体类（DI 冒烟与授权页装配因此自洽）
        services.AddScoped<Ai.Ports.IAiSkillPackageReader>(
            provider => provider.GetRequiredService<AiSkillPackageStore>());
        services.AddScoped<AiSkillReferenceGuard>();
        services.AddScoped<AiSkillDependencyValidator>();
        services.AddScoped<AiSkillVersionPublisher>();

        // 上下文预算/压缩算法（纯函数）：AI 会话存储（持久化侧）经此端口复用同一口径，避免算法下沉到适配器
        services.AddScoped<IAiContextBudgetPlanner, AiContextBudgetPlanner>();

        // 提案执行器：按 ToolKey 路由（文档提案先注册；工作流提案由 Workflow 模块注册各自实现）
        services.AddScoped<IAiToolActionExecutor, DocumentToolActionExecutor>();
        // 调度中心提案执行器：触发/暂停/恢复/新建/修改都复用管理端命令与调度端口，不另开写路径
        services.AddScoped<IAiToolActionExecutor, SchedulingTriggerActionExecutor>();
        services.AddScoped<IAiToolActionExecutor, SchedulingPauseActionExecutor>();
        services.AddScoped<IAiToolActionExecutor, SchedulingResumeActionExecutor>();
        services.AddScoped<IAiToolActionExecutor, SchedulingAddJobActionExecutor>();
        services.AddScoped<IAiToolActionExecutor, SchedulingUpdateJobActionExecutor>();

        // 可选 AI 增强端口的空实现：未装配 MudAdmin.AI 的宿主（JobWorker、模块 DI 冒烟）
        // 也需要能解析引用这些端口的 Handler；真实实现由 AddMudAdminAi 覆盖。
        services.TryAddScoped<IAiMemoryEmbeddingProvider, NullAiMemoryEmbeddingProvider>();
        services.TryAddScoped<IAiContextUsageProvider, NullAiContextUsageProvider>();
        services.TryAddScoped<IAiMemoryVectorSync, NullAiMemoryVectorSync>();

        // AI 资产关系端口的空实现：未装配持久化的宿主（DI 冒烟）同样要能解析命令/查询 Handler；
        // 真实实现由 AddMudAdminAiAssets 以 RemoveAll 覆盖，保证单一有效描述符且不依赖注册顺序。
        services.TryAddScoped<System.Ports.IAiAgentSubAgentStore, System.AiAsset.NullAiAgentSubAgentStore>();
        services.TryAddScoped<System.Ports.IAiAgentSkillStore, System.AiAsset.NullAiAgentSkillStore>();
        services.TryAddScoped<MudAdmin.Api.Contracts.Ai.IAiKnowledgeBindingAuthorizer,
            System.AiAsset.NullAiKnowledgeBindingAuthorizer>();

        // 自动运行结果投递：引擎终态路径与人工重投命令共用；各宿主经通用装配即可解析，避免漏注导致容器校验失败
        services.TryAddScoped<Ai.Automation.AiAgentRunDeliverer>();

        // 事务管道：补偿（外层，回滚后执行）先于事务行为注册，注册顺序即执行顺序
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(CompensationBehavior<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(TransactionPipelineBehavior<,>));

        return services;
    }
}