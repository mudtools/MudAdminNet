using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Expressions;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiOrchestration;

/// <summary>
/// AiOrchestration 模块装配：编排 DSL 编译、组件描述符、变量模板与表达式求值、DAG 执行器与运行态存储。
/// 只做服务注册，不承载 Web/Job 类型；控制器在 Api 程序集，托管服务在 Jobs 程序集。
/// </summary>
public static class AiOrchestrationModule
{
    /// <summary>本模块 Core 程序集（供宿主 ApplicationPart 之外的装配定位）。</summary>
    public static Assembly Assembly => typeof(AiOrchestrationModule).Assembly;

    public static IServiceCollection AddMudAdminAiOrchestrationModule(this IServiceCollection services,
        IConfiguration configuration)
    {
        // 实体映射贡献者经 DI 汇聚（TryAddEnumerable 幂等），不再依赖模块清单扫描发现
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityMappingContributor, AiOrchestrationEntityMappings>());

        services.AddOptions<AiOrchestrationOptions>()
            .Bind(configuration.GetSection(AiOrchestrationOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Orchestration 配置无效，请检查 MaxNodesPerRun/MaxConcurrentNodes/MaxLoopIterations/NodeTimeoutSeconds/LeaseSeconds")
            .ValidateOnStart();

        // 代码沙箱配置（Ai:Sandbox）：编译器据此拒绝含 Code 节点但总闸关闭的图
        services.AddOptions<AiSandboxOptions>()
            .Bind(configuration.GetSection(AiSandboxOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Sandbox 配置无效，请检查 Enabled/Provider/MaxConcurrent/TimeoutSeconds")
            .ValidateOnStart();

        // 回放/评测配置（Ai:Replay）：批跑总闸与并发上限（默认关闭，开启后评测才可发起）
        services.AddOptions<AiReplayOptions>()
            .Bind(configuration.GetSection(AiReplayOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Replay 配置无效，请检查 Enabled/MaxEvalParallel")
            .ValidateOnStart();

        // 自动回归配置（Ai:Eval:AutoRegression）：登记用例与漂移告警阈值（默认关闭，仅手动一键生成）
        services.AddOptions<AiEvalAutoRegressionOptions>()
            .Bind(configuration.GetSection(AiEvalAutoRegressionOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Eval:AutoRegression 配置无效，请检查 DriftThreshold")
            .ValidateOnStart();

        // 组件描述符是前端调色板与后端编译校验的唯一事实来源，进程内单例即可（清单不可变）
        services.TryAddSingleton<IAiNodeComponentRegistry, AiNodeComponentRegistry>();
        services.AddScoped<AiWorkflowCompiler>();
        // 发布体检复用同一编译器实例：Application 只依赖契约端口，模块保证唯一实现
        services.AddScoped<IAiWorkflowCompilePort>(static provider =>
            provider.GetRequiredService<AiWorkflowCompiler>());
        services.AddScoped<AiVariableTemplateRenderer>();

        // 运行态持久化（模块 Persistence）：检查点/事件/运行行；映射贡献者已注册到 DI 汇聚
        services.AddScoped<IAiWorkflowRunStore, AiWorkflowRunStore>(); services.AddScoped<IAiWorkflowRunOpsQueries, AiWorkflowRunOpsQueries>();
        services.AddScoped<IAiWorkflowCheckpointStore, AiWorkflowCheckpointStore>();
        services.AddScoped<IExecutionEventStore, AiExecutionEventStore>();

        // 回归评测：轨迹转用例、多策略批跑与 LLM-as-judge 报告
        services.AddScoped<IAiEvalSetStore, AiEvalSetStore>();
        services.AddScoped<IAiEvalCaseStore, AiEvalCaseStore>();
        services.AddScoped<IAiEvalRunStore, AiEvalRunStore>(); services.AddScoped<IAiEvalRunOpsQueries, AiEvalRunOpsQueries>();
        services.TryAddScoped<IAiEvalExecutionPort, UnavailableAiEvalExecutionPort>();
        services.AddScoped<AiEvalService>();
        services.AddScoped<AiEvalFromRunService>();
        services.AddScoped<AiEvalAutoRegressionService>();

        // 节点处理器：调度器整体注入 IEnumerable<IAiNodeHandler>；幂等登记避免宿主重复注册
        foreach (var handler in AiNodeHandlerSet.CreateDefault())
        {
            services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IAiNodeHandler), handler.GetType()));
        }

        // 回放/差异对比：事件时间线 → 冻结画布；纯读取，重放执行由编排层以种子画布驱动
        services.AddScoped<IAiReplayStateBuilder, AiReplayStateBuilder>();
        services.AddScoped<AiReplayService>();
        services.AddScoped<AiCheckpointForkService>();

        // 运行生命周期与录制器工厂：交互入口与分叉服务共用同一套建运行、开跑 CAS 与终态收口口径
        services.AddScoped<IAiWorkflowRunRecorderFactory, AiWorkflowRunRecorderFactory>();
        services.AddScoped<AiWorkflowRunLifecycle>();

        // DAG 调度器 + graph 分流入口：显式覆盖 AI 框架的 Unavailable 兜底，防装配顺序漂移
        services.AddScoped<AiWorkflowRunner>();
        var runnerDescriptor = ServiceDescriptor.Scoped<IAiOrchestrationRunner, AiOrchestrationRunner>();
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IAiOrchestrationRunner)))
        {
            services.Replace(runnerDescriptor);
        }
        else
        {
            services.Add(runnerDescriptor);
        }

        // 内置智能体模板读模型（列表/预览/套用为草稿）：只读端口，写入口仍是草稿命令
        services.AddScoped<IAiAgentTemplateStore, AiAgentTemplateStore>();

        // 内置智能体模板种子：必须登记到宿主 DI，否则安装与启动补种会静默漏掉模板行
        services.AddSingleton<IInstallSeedContributor, AiOrchestrationInstallSeedContributor>();

        return services;
    }
}
