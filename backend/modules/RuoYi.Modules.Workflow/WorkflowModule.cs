using System.Reflection;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;

using RuoYi.Infrastructure.Install;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Application.Completion;
using RuoYi.Modules.Workflow.Application.Listeners;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Install;
using RuoYi.Modules.Workflow.Persistence;

namespace RuoYi.Modules.Workflow;

/// <summary>
/// 工作流模块装配入口（模块范式见 docs/module-refactor-plan.md §5）：
/// 宿主接线三步——moduleAssemblies 清单加入 <see cref="Assembly"/>（实体映射/调度/ApplicationPart 共用）、
/// 调用 <see cref="AddRuoYiWorkflowModule"/> 注册模块私有服务、Api 另加 AddApplicationPart。
/// 实体映射经 <see cref="WorkflowEntityMappings"/>（IEntityMappingContributor）由清单扫描自动生效；
/// Command/Query Handler 由宿主 Mediator 源生成器扫描本程序集注册。
/// </summary>
public static class WorkflowModule
{
    /// <summary>自动化节点使用的命名 HttpClient（禁用自动重定向，超时 10s）</summary>
    public const string AutomationHttpClient = "workflow-automation";

    public static Assembly Assembly => typeof(WorkflowModule).Assembly;

    public static IServiceCollection AddRuoYiWorkflowModule(this IServiceCollection services)
    {
        services.AddHttpClient(AutomationHttpClient, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.AddScoped<IFlowCategoryRepository, FlowCategoryRepository>();
        services.AddScoped<IFlowSpelRepository, FlowSpelRepository>();
        services.AddScoped<IFlowDefinitionRepository, FlowDefinitionRepository>();
        services.AddScoped<IFlowFormRepository, FlowFormRepository>();
        services.AddScoped<IFlowFormCategoryRepository, FlowFormCategoryRepository>();
        services.AddScoped<IFlowFormDataRepository, FlowFormDataRepository>();
        services.AddScoped<IFlowFormAttachmentOwnerLookup, FlowFormAttachmentOwnerLookup>();
        services.AddScoped<WorkflowFormAttachmentGuard>();
        services.AddScoped<IWorkflowIdGenerator, WorkflowIdGenerator>();

        // 引擎运行时（实例/任务/办理人/历史任务）与流转引擎
        services.AddScoped<IFlowEngineRepository, FlowEngineRepository>();
        services.AddScoped<WorkflowAssigneeService>();
        services.AddScoped<IWorkflowCompletionStep, CompletionLoadStep>();
        services.AddScoped<IWorkflowCompletionStep, CompletionVariablesStep>();
        services.AddScoped<IWorkflowCompletionStep, CompletionTargetStep>();
        services.AddScoped<WorkflowCompletionChain>();
        services.AddScoped<WarmFlowEngine>();
        services.AddScoped<WorkflowAutomationExecutor>();
        services.AddScoped<WorkflowUrgeService>();
        services.AddScoped<WorkflowTimerStartService>();

        services.AddScoped<IWorkflowSpelBeanResolver, WorkflowSpelBeanResolver>();
        services.AddScoped<IWorkflowSpelBean, SpelRuleComponentBean>();

        // 监听器体系：节点/定义监听器由应用以 IWorkflowListener 注册（Path 对齐设计器 listener_path），
        // 内置全局监听器复刻源 WorkflowGlobalListener 的变量注入与办理人改派语义
        services.AddScoped<WorkflowListenerDispatcher>();
        services.AddScoped<IWorkflowGlobalListener, RuoYiGlobalListener>();

        // 示例业务：请假单 + 流程状态回调（业务状态回写）
        services.AddScoped<ITestLeaveRepository, TestLeaveRepository>();
        services.AddScoped<IFlowProcessListener, TestLeaveProcessListener>();
        // 状态广播端口（引擎与跨栈回调入口共用；模块未装配时该端口不可解析）
        services.AddScoped<IFlowStatusBroadcaster, FlowStatusBroadcaster>();

        // 模块翻译类型（分类 id → 名称）由模块注册，共享内核只负责按类型键派发
        services.AddScoped<RuoYi.Api.Contracts.Translation.ITranslationProvider, FlowCategoryNameTranslationProvider>();

        // 安装向导种子：流程分类 / SpEL 表达式 / 请假示例流程（安装完成后即可直接体验工作流）
        services.AddSingleton<IInstallSeedContributor, WorkflowInstallSeedContributor>();

        // 模块校验器由模块自己注册（宿主 AddRuoYiApplication 只扫 Application 程序集）
        services.AddValidatorsFromAssembly(Assembly);
        return services;
    }
}
