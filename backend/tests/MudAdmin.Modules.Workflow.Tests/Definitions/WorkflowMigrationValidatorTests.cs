using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 实例版本迁移校验器纯单元测试：只覆盖「加载 + 判定」梯次的拒绝文案，
/// 不涉及数据库；映射改写与落库的正向链路由 <c>FlowEngineSqliteTests.Migrate</c> 集成用例守护。
/// </summary>
public sealed class WorkflowMigrationValidatorTests
{
    private static FlowInstance RunningInstance(long id = 1, long definitionId = 10) => new()
    {
        Id = id,
        DefinitionId = definitionId,
        FlowStatus = WorkflowStatus.Waiting,
        NodeCode = "apply"
    };

    private static FlowDefinition Definition(long id, string flowCode, int isPublish = WorkflowPublishStatus.Published)
        => new() { Id = id, FlowCode = flowCode, Version = $"v{id}", IsPublish = isPublish };

    private static FlowTask NewTask(long id, string nodeCode, long? tokenId = null, string? pendingHandlers = null)
        => new()
        {
            Id = id,
            NodeCode = nodeCode,
            NodeName = nodeCode,
            TokenId = tokenId,
            PendingHandlers = pendingHandlers
        };

    private static WorkflowMigrationValidator CreateValidator(
        IFlowDefinitionRepository definitions, IFlowEngineRepository runtime, IFlowFormDataRepository formData)
        => new(definitions, runtime, formData);

    private static void StubInstance(IFlowEngineRepository runtime, FlowInstance? instance)
        => runtime.GetInstanceAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(instance));

    private static void StubDefinitions(IFlowDefinitionRepository definitions)
        => definitions.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult<FlowDefinition?>(Definition((long)callInfo[0], "leave")));

    [Fact]
    public async Task 实例不存在应拒绝迁移()
    {
        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, null);
        var validator = CreateValidator(Substitute.For<IFlowDefinitionRepository>(), runtime,
            Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 2, null, CancellationToken.None));
        Assert.Equal("流程实例获取失败!", ex.Message);
    }

    [Theory]
    [InlineData(WorkflowStatus.Finish)]
    [InlineData(WorkflowStatus.Termination)]
    [InlineData(WorkflowStatus.Invalid)]
    public async Task 非运行态实例应拒绝迁移(string status)
    {
        var runtime = Substitute.For<IFlowEngineRepository>();
        var instance = RunningInstance();
        instance.FlowStatus = status;
        StubInstance(runtime, instance);
        var validator = CreateValidator(Substitute.For<IFlowDefinitionRepository>(), runtime,
            Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 2, null, CancellationToken.None));
        Assert.Equal("仅运行中或已退回的流程支持版本迁移", ex.Message);
    }

    [Fact]
    public async Task 目标版本不同流程编码应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition(10, "leave")));
        definitions.GetAsync(20, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition(20, "expense")));

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 20, null, CancellationToken.None));
        Assert.Equal("只能迁移到同一流程编码的版本", ex.Message);
    }

    [Fact]
    public async Task 目标版本与当前相同应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition(10, "leave")));

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 10, null, CancellationToken.None));
        Assert.Equal("目标版本与当前版本相同，无需迁移", ex.Message);
    }

    [Fact]
    public async Task 目标版本未发布应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition(10, "leave")));
        definitions.GetAsync(20, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition(20, "leave", WorkflowPublishStatus.Unpublished)));

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 20, null, CancellationToken.None));
        Assert.Equal("目标版本未发布，不能迁移", ex.Message);
    }

    [Fact]
    public async Task 无在途待办应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        StubDefinitions(definitions);

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        runtime.GetTasksAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowTask>>([]));
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 20, null, CancellationToken.None));
        Assert.Equal("当前没有可迁移的待办任务", ex.Message);
    }

    [Fact]
    public async Task 顺签队列中的待办应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        StubDefinitions(definitions);

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        runtime.GetTasksAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowTask>>([NewTask(100, "audit", null, "u1,u2")]));
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 20, null, CancellationToken.None));
        Assert.Equal("存在顺签队列中的待办，暂不支持版本迁移", ex.Message);
    }

    [Fact]
    public async Task 缺少活跃令牌应拒绝迁移()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        StubDefinitions(definitions);

        var runtime = Substitute.For<IFlowEngineRepository>();
        StubInstance(runtime, RunningInstance());
        runtime.GetTasksAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowTask>>([NewTask(100, "audit", 5)]));
        runtime.GetTokensAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowToken>>([]));
        var validator = CreateValidator(definitions, runtime, Substitute.For<IFlowFormDataRepository>());

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => validator.BuildAsync(1, 20, null, CancellationToken.None));
        Assert.Equal("流程存在汇聚、事件、子流程或未关联待办的执行令牌，暂不支持版本迁移", ex.Message);
    }
}
