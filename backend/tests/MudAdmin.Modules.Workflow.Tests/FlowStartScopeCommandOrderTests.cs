using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class FlowStartScopeCommandOrderTests
{
    [Fact]
    public async Task 保存定义范围_必须先锁定目标再校验存在性()
    {
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetAsync(100, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(new FlowDefinition { Id = 100 }));
        var handler = new SaveFlowStartScopeCommandHandler(scopes, definitions,
            Substitute.For<ISystemDirectory>());

        await handler.Handle(new SaveFlowStartScopeCommand(100, new FlowStartScopeBo()),
            CancellationToken.None);

        Received.InOrder(() =>
        {
            _ = scopes.AcquireTargetLockAsync(FlowStartScopeTarget.Definition, 100,
                Arg.Any<CancellationToken>());
            _ = definitions.GetAsync(100, Arg.Any<CancellationToken>());
            _ = scopes.ReplaceAsync(FlowStartScopeTarget.Definition, 100,
                Arg.Any<IReadOnlyList<FlowStartScope>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task 保存分类范围_必须先锁定目标再校验存在性()
    {
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var categories = Substitute.For<IFlowCategoryRepository>();
        categories.GetAsync(500, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowCategory?>(new FlowCategory { CategoryId = 500 }));
        var handler = new SaveFlowCategoryStartScopeCommandHandler(scopes, categories,
            Substitute.For<ISystemDirectory>());

        await handler.Handle(new SaveFlowCategoryStartScopeCommand(500, new FlowStartScopeBo()),
            CancellationToken.None);

        Received.InOrder(() =>
        {
            _ = scopes.AcquireTargetLockAsync(FlowStartScopeTarget.Category, 500,
                Arg.Any<CancellationToken>());
            _ = categories.GetAsync(500, Arg.Any<CancellationToken>());
            _ = scopes.ReplaceAsync(FlowStartScopeTarget.Category, 500,
                Arg.Any<IReadOnlyList<FlowStartScope>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task 复制定义_必须先锁定源再读取并复制范围()
    {
        const long sourceId = 100;
        const long copiedId = 101;
        var source = new FlowDefinition
        {
            Id = sourceId,
            FlowCode = "copy_scope",
            FlowName = "复制范围",
            Version = "1"
        };
        var (nodes, skips) = FlowSkeleton.Build(sourceId);
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetAsync(sourceId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FlowDefinition?>(source));
        repository.GetByFlowCodeAsync(source.FlowCode, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([source]));
        repository.GetNodesAsync(sourceId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowNode>>(nodes));
        repository.GetSkipsAsync(sourceId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowSkip>>(skips));
        repository.When(item => item.AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>()))
            .Do(call => call.Arg<FlowDefinition>().Id = copiedId);
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var handler = new CopyFlowDefinitionCommandHandler(repository, scopes);

        Assert.True(await handler.Handle(new CopyFlowDefinitionCommand(sourceId), CancellationToken.None));

        Received.InOrder(() =>
        {
            _ = scopes.AcquireTargetLockAsync(FlowStartScopeTarget.Definition, sourceId,
                Arg.Any<CancellationToken>());
            _ = repository.GetAsync(sourceId, Arg.Any<CancellationToken>());
            _ = repository.AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
            _ = scopes.CopyForDefinitionAsync(sourceId, copiedId, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task 删除定义_必须先清理并锁定范围再删除目标()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetHistoryUsedDefinitionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<long>>([]));
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var timerStart = new WorkflowTimerStartService(Substitute.For<IFlowEngineRepository>(),
            TimeProvider.System, Options.Create(new DisplayOptions()),
            NullLogger<WorkflowTimerStartService>.Instance);
        var handler = new DeleteFlowDefinitionCommandHandler(repository, scopes, timerStart);

        await handler.Handle(new DeleteFlowDefinitionCommand([100]), CancellationToken.None);

        Received.InOrder(() =>
        {
            _ = scopes.DeleteByDefinitionsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>());
            _ = repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task 删除分类_必须先清理并锁定范围再删除目标()
    {
        var repository = Substitute.For<IFlowCategoryRepository>();
        repository.DeleteAsync(500, Arg.Any<CancellationToken>()).Returns(1);
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var handler = new DeleteFlowCategoryCommandHandler(repository, scopes);

        await handler.Handle(new DeleteFlowCategoryCommand(500), CancellationToken.None);

        Received.InOrder(() =>
        {
            _ = scopes.DeleteByCategoryAsync(500, Arg.Any<CancellationToken>());
            _ = repository.DeleteAsync(500, Arg.Any<CancellationToken>());
        });
    }
}
