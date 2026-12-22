using System.Reflection;

using FluentValidation;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Conditions;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.Workflow;

/// <summary>
/// 工作流模块装配入口（模块范式见 docs/需求说明-01-系统基础设施.md）：
/// 宿主接线三步——moduleAssemblies 清单加入 <see cref="Assembly"/>（实体映射/调度/ApplicationPart 共用）、
/// 调用 <see cref="AddMudAdminWorkflowModule"/> 注册模块私有服务、Api 另加 AddApplicationPart。
/// 实体映射经 <see cref="WorkflowEntityMappings"/>（IEntityMappingContributor）由清单扫描自动生效；
/// Command/Query Handler 由宿主 Mediator 源生成器扫描本程序集注册。
/// </summary>
public static class WorkflowModule
{
    /// <summary>自动化节点使用的命名 HttpClient（禁用自动重定向，超时 10s）</summary>
    public const string AutomationHttpClient = "workflow-automation";

    public static Assembly Assembly => typeof(WorkflowModule).Assembly;

    public static IServiceCollection AddMudAdminWorkflowModule(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<WorkflowDesignerOptions>(configuration.GetSection(WorkflowDesignerOptions.SectionName));
        services.AddOptions<WorkflowStartScopeOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                configuration.GetSection(WorkflowStartScopeOptions.SectionName).Bind(options))
            .Validate(options => options.UnconfiguredPolicy is WorkflowStartScopeOptions.AdminOnly
                    or WorkflowStartScopeOptions.Everyone,
                "工作流未配置发起范围策略必须为 AdminOnly 或 Everyone")
            .ValidateOnStart();

        services.AddHttpClient(AutomationHttpClient, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => PublicAddressGuard.CreateHandler("自动化 HTTP "));
        // 连接器出站：禁用重定向与 Cookie，连接层固定已验证 IP，超时由每次调用的连接器配置控制
        services.AddHttpClient(WorkflowConnectorExecutor.HttpClientName,
                client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => PublicAddressGuard.CreateHandler("自动化 HTTP "));

        services.AddScoped<IFlowCategoryRepository, FlowCategoryRepository>();
        services.AddScoped<IFlowSpelRepository, FlowSpelRepository>();
        services.AddScoped<IFlowDefinitionRepository, FlowDefinitionRepository>();
        services.AddScoped<IFlowFormRepository, FlowFormRepository>();
        services.AddScoped<IFlowFormCategoryRepository, FlowFormCategoryRepository>();
        services.AddScoped<IFlowFormDataRepository, FlowFormDataRepository>();
        services.AddScoped<IFlowFormAttachmentOwnerLookup, FlowFormAttachmentOwnerLookup>();
        services.AddScoped<WorkflowFormAttachmentGuard>();
        services.AddScoped<WorkflowFormStartService>();
        services.AddScoped<WorkflowFormSubmissionService>();
        services.AddScoped<WorkflowFormPublishService>();
        services.AddScoped<WorkflowDesignerFormService>();
        services.AddScoped<WorkflowDefinitionStartGuard>();

        // 引擎运行时（实例/任务/办理人/历史任务）与流转引擎
        services.AddScoped<IFlowEngineRepository, FlowEngineRepository>();
        services.AddScoped<IFlowTaskWriteReceiptStore, FlowTaskWriteReceiptStore>();
        services.AddScoped<FlowTaskWriteCoordinator>();
        services.AddScoped<IFlowStartWriteReceiptStore, FlowStartWriteReceiptStore>();
        services.AddScoped<FlowStartWriteCoordinator>();
        services.AddScoped<WorkflowTaskAccessGuard>();
        services.AddScoped<WorkflowAssigneeService>();
        services.AddScoped<IWorkflowCompletionStep, CompletionLoadStep>();
        services.AddScoped<IWorkflowCompletionStep, CompletionVariablesStep>();
        services.AddScoped<IWorkflowCompletionStep, CompletionTargetStep>();
        services.AddScoped<WorkflowCompletionChain>();
        services.AddScoped<WorkflowEngine>();
        // 表单子域启动/办理只经端口，不注入引擎具体类型（跨子域解耦的唯一接缝）
        services.AddScoped<IWorkflowInstanceFacade>(sp => sp.GetRequiredService<WorkflowEngine>());
        // 引擎协作者：待办/令牌写入、状态回写/通知、超时策略、任务变更、任务创建（引擎只保留推进编排）
        services.AddScoped<WorkflowTaskWriter>();
        services.AddScoped<WorkflowNotifier>();
        services.AddScoped<WorkflowTimeoutPolicy>();
        services.AddScoped<WorkflowTaskAssignmentService>();
        services.AddScoped<WorkflowNextTaskPlanner>();
        services.AddScoped<WorkflowInterventionService>();
        services.AddScoped<WorkflowMigrationValidator>();
        services.AddScoped<WorkflowMigrationApplier>();
        services.AddScoped<WorkflowAdvancementService>();
        services.AddScoped<WorkflowEventWaitService>();
        services.AddScoped<WorkflowInstanceLifecycleService>();
        services.AddScoped<WorkflowTaskCompletionService>();
        services.AddScoped<WorkflowCompletionOutcomeWriter>();
        services.AddScoped<WorkflowTakeBackService>();
        services.AddScoped<WorkflowTaskVotingService>();
        services.AddScoped<WorkflowStartContextLoader>();
        services.AddScoped<WorkflowStartInstanceWriter>();
        services.AddScoped<WorkflowAutoStartService>();
        services.AddScoped<WorkflowInstanceStarter>();
        services.AddScoped<WorkflowSubProcessService>();
        // 子流程启动端口：构造期不解析引擎，调用期从同一作用域取，避免 引擎→任务创建→引擎 的构造环
        services.AddScoped<IWorkflowSubProcessLauncher>(sp => new DeferredSubProcessLauncher(sp));
        services.AddScoped<WorkflowAutomationExecutor>();
        // 可穿透节点处理器（按 NodeKind 解析）：新增种类只需注册处理器，不改推进核心
        services.AddScoped<IWorkflowNodeHandler, CcNodeHandler>();
        services.AddScoped<IWorkflowNodeHandler, AutomationNodeHandler>();
        services.AddScoped<IWorkflowNodeHandler, DecisionNodeHandler>();
        services.AddScoped<WorkflowNodeHandlerRegistry>();
        services.AddScoped<WorkflowUrgeService>();
        services.AddScoped<WorkflowTimerStartService>();
        services.AddScoped<WorkflowSubProcessGraphValidator>();
        services.AddScoped<WorkflowConditionValidator>();
        services.AddScoped<WorkflowDesignerValidationService>();
        services.AddScoped<IWorkflowDefinitionSemanticValidator>(sp =>
            sp.GetRequiredService<WorkflowDesignerValidationService>());

        // 单据数据导出护栏（内部调优，不落文件；需要时由 Workflow__FormData__ExportMaxRows 注入）
        services.Configure<WorkflowFormDataOptions>(configuration.GetSection(WorkflowFormDataOptions.SectionName));

        // 集成子系统：触发器（事件/Webhook/定时）与连接器
        services.Configure<WorkflowIntegrationOptions>(configuration.GetSection("Workflow:Integration"));
        services.AddScoped<IWorkflowIntegrationRepository, WorkflowIntegrationRepository>();
        services.AddScoped<WorkflowTriggerInitiatorDirectory>();
        services.AddScoped<WorkflowTriggerDispatcher>();
        services.AddScoped<WorkflowConnectorOutboundPolicy>();
        services.AddScoped<WorkflowConnectorConfigValidator>();
        services.AddScoped<WorkflowConnectorHttpSender>();
        services.AddScoped<WorkflowConnectorExecutor>();

        // 打印模板（绑定表单版本，渲染端口由 Documents 适配器实现）
        services.AddScoped<IFlowPrintTemplateRepository, FlowPrintTemplateRepository>();

        // 委托代理（有效期内任务创建时把委托人替换为代理人）
        services.AddScoped<IFlowDelegateRepository, FlowDelegateRepository>();

        // 人工发起范围：列表/详情/提交共用同一授权端口
        services.AddScoped<IWorkflowStartAuthorizer, WorkflowStartAuthorizer>();
        services.AddScoped<WorkflowStartScopeInheritanceResolver>();
        services.AddScoped<Lazy<IResourceGrantInheritanceResolver>>(sp =>
            new Lazy<IResourceGrantInheritanceResolver>(
                sp.GetRequiredService<WorkflowStartScopeInheritanceResolver>));
        services.AddSingleton(WorkflowResourceAccess.Definition);
        services.AddSingleton(WorkflowResourceAccess.Category);

        services.AddScoped<IWorkflowSpelBeanResolver, WorkflowSpelBeanResolver>();
        services.AddScoped<IWorkflowSpelBean, SpelRuleComponentBean>();

        // 监听器体系：节点/定义监听器由应用以 IWorkflowListener 注册（Path 对齐设计器 listener_path），
        // 内置全局监听器复刻源 WorkflowGlobalListener 的变量注入与办理人改派语义
        services.AddScoped<WorkflowListenerDispatcher>();
        services.AddScoped<IWorkflowGlobalListener, MudAdminGlobalListener>();

        // 示例业务：请假单 + 流程状态回调（业务状态回写）
        services.AddScoped<ITestLeaveRepository, TestLeaveRepository>();
        services.AddScoped<MudAdmin.Api.Contracts.Workflow.IBusinessStatusSink, TestLeaveStatusSink>();

        // 模块翻译类型（分类 id → 名称）由模块注册，共享内核只负责按类型键派发
        services.AddScoped<MudAdmin.Api.Contracts.Translation.ITranslationProvider, FlowCategoryNameTranslationProvider>();

        // 安装向导种子：流程分类 / SpEL 表达式 / 请假示例流程（安装完成后即可直接体验工作流）
        services.AddSingleton<IInstallSeedContributor, WorkflowInstallSeedContributor>();

        // 模块校验器由模块自己注册（宿主 AddMudAdminApplication 只扫 Application 程序集）
        services.AddValidatorsFromAssembly(Assembly);
        return services;
    }

    /// <summary>
    /// 子流程端口的按需实现：把「任务创建 → 子流程 → 推进 → 任务创建」的构造环
    /// 推迟到调用期解析，构造期只持有容器引用。
    /// </summary>
    private sealed class DeferredSubProcessLauncher(IServiceProvider provider) : IWorkflowSubProcessLauncher
    {
        private WorkflowSubProcessService Inner => provider.GetRequiredService<WorkflowSubProcessService>();

        public Task LaunchAsync(FlowInstance parent, FlowNode node, WorkflowSubProcessConfig config,
            FlowToken token, IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
            => Inner.LaunchAsync(parent, node, config, token, variables, ct);

        public Task TerminateChildrenAsync(long parentInstanceId, string reason, CancellationToken ct)
            => Inner.TerminateChildrenAsync(parentInstanceId, reason, ct);

        public Task ResumeParentAsync(FlowInstance child, CancellationToken ct)
            => Inner.ResumeParentAsync(child, ct);
    }
}
