using FreeSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Application;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Demo;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application.Spel;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Platform.Storage;
using MudAdmin.Testing;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 工作流模块 DI 冒烟（自包含组合，不依赖 Api 宿主）：核心装配 + 模块装配 + 自装 Mediator 源生成器，
/// 验证模块仓储/Command/Query Handler 可解析、校验器已注册，且实体映射贡献者经模块清单生效（不连库）。
/// </summary>
public class DiSmokeTests
{
    private static WebApplication BuildHost(IReadOnlyDictionary<string, string?>? configurationOverrides = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();

        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = true;
            o.ValidateScopes = true;
        });

        var configurationValues = new Dictionary<string, string?>
        {
            ["FreeSql:Provider"] = "mysql",
            ["FreeSql:ConnectionString"] = "Server=localhost;Database=mudadmin_workflow_smoke;Uid=root;Pwd=placeholder;",
            // 与生产宿主一致：调度端口由 AddMudAdminScheduling 提供（调度中心读模型依赖）
            ["Scheduling:InstanceId"] = "workflow-di",
            ["Scheduling:UseAdoStore"] = "false",
            ["Scheduling:ManageOnly"] = "false",
            ["Scheduling:InstanceRegistry"] = "Single"
        };
        if (configurationOverrides is not null)
        {
            foreach (var (key, value) in configurationOverrides)
            {
                configurationValues[key] = value;
            }
        }

        // 自包含组合不依赖宿主 appsettings：给 FreeSql 一个占位连接串（Build/映射自检均不连库）
        builder.Configuration.AddInMemoryCollection(configurationValues);

        builder.Services.AddMudAdminApplication();
        builder.Services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        builder.Services.AddMudAdminTestWeb(builder.Configuration, [WorkflowModule.Assembly]);
// 对象存储已从 AddMudAdminPlatform 迁出（Platform.Storage），本组合模拟 Web 宿主需显式装配
builder.Services.AddMudAdminStorage(builder.Configuration);
        builder.Services.AddMudAdminScheduling(builder.Configuration, WorkflowModule.Assembly);
        builder.Services.AddMudAdminWorkflowModule(builder.Configuration);
        builder.Services.AddControllers().AddApplicationPart(WorkflowModule.Assembly);

        return builder.Build();
    }

    [Fact]
    public void 模块服务与处理器应在容器中可解析()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<IFlowCategoryRepository>());
        Assert.NotNull(sp.GetRequiredService<IFlowSpelRepository>());

        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<AddFlowCategoryCommand, object?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<UpdateFlowCategoryCommand, object?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<DeleteFlowCategoryCommand, object?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowCategoryListQuery,
            IReadOnlyList<FlowCategoryVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowCategoryTreeQuery,
            IReadOnlyList<FlowCategoryTreeVo>>>());

        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<AddFlowSpelCommand, object?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowSpelPageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowSpelVo>>>());

        Assert.NotNull(sp.GetRequiredService<IFlowDefinitionRepository>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<AddFlowDefinitionCommand, long>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<PublishFlowDefinitionCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<ImportFlowDefinitionCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowDefinitionPageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowDefinitionVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowDefinitionJsonQuery, string>>());

        // 设计器后端（/workflow/designer/**）
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Directory.ISystemDirectory>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<SaveDesignerDefinitionCommand, DesignerSaveVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetDesignerDefinitionQuery, DefJson>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowChartQuery, DefJson>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetHandlerResultQuery, HandlerSelectVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetNodeExtQuery,
            IReadOnlyList<NodeExtVo>>>());

        // 实例/任务查询侧
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowInstancePageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowInstanceVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowHisTaskTimelineQuery,
            FlowHisTaskTimelineVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowTaskWaitPageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowTaskVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowTaskFinishPageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowHisTaskVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>());

        // 办理写侧（引擎）
        Assert.NotNull(sp.GetRequiredService<IFlowEngineRepository>());
        Assert.NotNull(sp.GetRequiredService<WorkflowEngine>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<StartFlowCommand, FlowStartVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<CompleteFlowTaskCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<TerminateFlowTaskCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<CancelFlowCommand, bool>>());

        // 示例业务：请假单 + 流程状态回调
        Assert.NotNull(sp.GetRequiredService<ITestLeaveRepository>());
        Assert.Contains(sp.GetServices<MudAdmin.Api.Contracts.Workflow.IBusinessStatusSink>(),
            sink => sink is TestLeaveStatusSink);
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<AddTestLeaveCommand, TestLeaveVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<SubmitTestLeaveCommand, TestLeaveVo>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetTestLeavePageQuery,
            MudAdmin.SharedKernel.Domain.PageResult<TestLeaveVo>>>());

        // 事件等待（定时扫描 / 消息投递）
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetFlowEventWaitListQuery,
            MudAdmin.SharedKernel.Domain.PageResult<FlowEventWaitVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<DeliverEventMessageCommand, int>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<ScanEventTimersCommand, int>>());

        // 任务维护：改派 / 催办
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<UpdateTaskAssigneeCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<UrgeFlowTaskCommand, int>>());
        Assert.NotNull(sp.GetRequiredService<WorkflowUrgeService>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<BackProcessCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<DeleteFlowInstancesCommand, bool>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<DeleteFlowInstancesByBusinessIdsCommand, bool>>());
    }

    /// <summary>
    /// 上帝类拆分后的协作者必须在真实容器中可解析（ValidateOnBuild/ValidateScopes 已开启）：
    /// 依赖无默认值、Scoped 不自捕获更长生命周期，解析失败即红。
    /// </summary>
    [Fact]
    public void 拆分后的协作者应在作用域中可解析()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<WorkflowInstanceStarter>());
        Assert.NotNull(sp.GetRequiredService<WorkflowTaskCompletionService>());
        Assert.NotNull(sp.GetRequiredService<WorkflowCompletionOutcomeWriter>());
        Assert.NotNull(sp.GetRequiredService<WorkflowTakeBackService>());
        Assert.NotNull(sp.GetRequiredService<WorkflowTaskAssignmentService>());
        Assert.NotNull(sp.GetRequiredService<WorkflowTaskVotingService>());
        Assert.NotNull(sp.GetRequiredService<WorkflowConnectorExecutor>());
        Assert.NotNull(sp.GetRequiredService<IWorkflowSubProcessLauncher>());
        Assert.NotNull(sp.GetRequiredService<IWorkflowInstanceFacade>());
    }

    [Fact]
    public void 设计器Options应使用流程状态默认值()
    {
        var app = BuildHost();
        var options = app.Services.GetRequiredService<IOptions<WorkflowDesignerOptions>>().Value;

        Assert.Empty(options.ChartStatusColor);
        Assert.Equal(WorkflowChartStatus.Colors, options.ResolveChartStatusColor().ToArray());
        Assert.True(options.TopTextShow);
    }

    [Fact]
    public void 设计器Options应绑定自定义配置并处理空颜色()
    {
        var app = BuildHost(new Dictionary<string, string?>
        {
            ["Workflow:Designer:ChartStatusColor:0"] = "1,2,3",
            ["Workflow:Designer:ChartStatusColor:1"] = "4,5,6",
            ["Workflow:Designer:ChartStatusColor:2"] = "7,8,9",
            ["Workflow:Designer:TopTextShow"] = "false"
        });
        var options = app.Services.GetRequiredService<IOptions<WorkflowDesignerOptions>>().Value;

        Assert.Equal(["1,2,3", "4,5,6", "7,8,9"], options.ResolveChartStatusColor().ToArray());
        Assert.False(options.TopTextShow);

        var empty = Options.Create(new WorkflowDesignerOptions { ChartStatusColor = [] }).Value;
        Assert.Equal(WorkflowChartStatus.Colors, empty.ResolveChartStatusColor().ToArray());
    }

    [Fact]
    public void 模块校验器应经模块装配注册()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotEmpty(sp.GetServices<FluentValidation.IValidator<FlowCategoryBo>>());
        Assert.NotEmpty(sp.GetServices<FluentValidation.IValidator<AddFlowCategoryCommand>>());
        Assert.NotEmpty(sp.GetServices<FluentValidation.IValidator<FlowSpelBo>>());
    }

    [Fact]
    public void 模块翻译实现应注册为分类名称翻译()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var provider = sp.GetServices<MudAdmin.Api.Contracts.Translation.ITranslationProvider>()
            .Single(item => item.TypeKey == WorkflowConstants.CategoryIdToName);
        Assert.IsType<MudAdmin.Modules.Workflow.Persistence.FlowCategoryNameTranslationProvider>(provider);
    }

    [Fact]
    public void 模块实体映射应经贡献点生效()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        var category = fsql.CodeFirst.GetTableByEntity(typeof(FlowCategory));
        Assert.NotNull(category);
        Assert.Equal("flow_category", category!.DbName);
        Assert.NotEmpty(category.Primarys);

        var spel = fsql.CodeFirst.GetTableByEntity(typeof(FlowSpel));
        Assert.NotNull(spel);
        Assert.Equal("flow_spel", spel!.DbName);

        var definition = fsql.CodeFirst.GetTableByEntity(typeof(FlowDefinition));
        Assert.NotNull(definition);
        Assert.Equal("flow_definition", definition!.DbName);

        Assert.Equal("flow_node", fsql.CodeFirst.GetTableByEntity(typeof(FlowNode))!.DbName);
        Assert.Equal("flow_skip", fsql.CodeFirst.GetTableByEntity(typeof(FlowSkip))!.DbName);
        Assert.Equal("flow_instance", fsql.CodeFirst.GetTableByEntity(typeof(FlowInstance))!.DbName);
        Assert.Equal("flow_his_task", fsql.CodeFirst.GetTableByEntity(typeof(FlowHisTask))!.DbName);
        Assert.Equal("flow_task", fsql.CodeFirst.GetTableByEntity(typeof(FlowTask))!.DbName);
        Assert.Equal("flow_task_user", fsql.CodeFirst.GetTableByEntity(typeof(FlowTaskUser))!.DbName);
        Assert.Equal("test_leave", fsql.CodeFirst.GetTableByEntity(typeof(TestLeave))!.DbName);
        Assert.Equal("flow_event_wait", fsql.CodeFirst.GetTableByEntity(typeof(FlowEventWait))!.DbName);
    }
}
