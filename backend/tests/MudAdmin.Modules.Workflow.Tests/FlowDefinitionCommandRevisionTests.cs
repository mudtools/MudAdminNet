using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>定义更新、发布与取消发布的修订号及不可变状态门禁</summary>
public sealed class FlowDefinitionCommandRevisionTests
{
    private const long DefinitionId = 8001;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    public async Task 更新_期望修订号缺失或非法时拒绝读取(string? expectedRevision)
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var handler = new UpdateFlowDefinitionCommandHandler(repository);

        var error = await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new UpdateFlowDefinitionCommand(new FlowDefinitionBo
            {
                Id = DefinitionId,
                ExpectedRevision = expectedRevision
            }), CancellationToken.None).AsTask());

        Assert.Contains("修订号", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新_修订号不一致时拒绝写入()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(new FlowDefinition
            {
                Id = DefinitionId,
                FlowCode = "leave",
                DesignRevision = 2
            }));

        var error = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            new UpdateFlowDefinitionCommandHandler(repository).Handle(new UpdateFlowDefinitionCommand(
                new FlowDefinitionBo { Id = DefinitionId, ExpectedRevision = "1" }), CancellationToken.None).AsTask());

        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(WorkflowPublishStatus.Published)]
    [InlineData(WorkflowPublishStatus.Expired)]
    public async Task 更新_已发布或已失效定义禁止原地修改(int status)
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(new FlowDefinition
            {
                Id = DefinitionId,
                FlowCode = "leave",
                IsPublish = status,
                DesignRevision = 0
            }));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            new UpdateFlowDefinitionCommandHandler(repository).Handle(new UpdateFlowDefinitionCommand(
                new FlowDefinitionBo { Id = DefinitionId, ExpectedRevision = "0" }), CancellationToken.None).AsTask());

        Assert.Contains("禁止原地修改", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布_先锁版本族再重读并拒绝过期修订号()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var calls = new List<string>();
        var initial = Definition("leave", 1);
        var current = Definition("leave", 2);
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(initial));
        repository.LockFlowCodeAsync("leave", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("lock");
                return Task.CompletedTask;
            });
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("reread");
                return Task.FromResult<FlowDefinition?>(current);
            });
        var handler = PublishHandler(repository);

        var error = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(new PublishFlowDefinitionCommand(DefinitionId, new PublishFlowDefinitionBo { ExpectedRevision = "1" }), CancellationToken.None).AsTask());

        Assert.Equal(["lock", "reread"], calls);
        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().UpdatePublishStatusAsync(Arg.Any<IReadOnlyList<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布_同编码旧版本状态更新后自身修订号递增()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var current = Definition("leave", 0);
        var old = new FlowDefinition
        {
            Id = 8002,
            FlowCode = "leave",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published
        };
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(current));
        repository.GetNodesAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowNode>>(nodes));
        repository.GetSkipsAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowSkip>>(skips));
        repository.GetByFlowCodeAsync("leave", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([old, current]));
        repository.GetUsedDefinitionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<long>>([old.Id]));
        repository.UpdatePublishStatusAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(1));
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<FlowDefinition>().DesignRevision++;
                return Task.FromResult(true);
            });

        Assert.True(await PublishHandler(repository).Handle(
            new PublishFlowDefinitionCommand(DefinitionId, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), CancellationToken.None));

        Assert.Equal(WorkflowPublishStatus.Published, current.IsPublish);
        Assert.Equal(1L, current.DesignRevision);
        await repository.Received(1).LockFlowCodeAsync("leave", Arg.Any<CancellationToken>());
        await repository.Received(1).UpdatePublishStatusAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Single() == old.Id),
            WorkflowPublishStatus.Expired, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消发布_仅允许已发布定义()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(Definition("leave", 0)));

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            new UnPublishFlowDefinitionCommandHandler(repository, Timer()).Handle(
                new UnPublishFlowDefinitionCommand(DefinitionId, "0"), CancellationToken.None).AsTask());

        Assert.Contains("仅已发布", error.Message, StringComparison.Ordinal);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
    }

    private static FlowDefinition Definition(string flowCode, long revision) => new()
    {
        Id = DefinitionId,
        FlowCode = flowCode,
        FlowName = "请假",
        IsPublish = WorkflowPublishStatus.Unpublished,
        DesignRevision = revision
    };

    private static PublishFlowDefinitionCommandHandler PublishHandler(IFlowDefinitionRepository repository)
    {
        var forms = Substitute.For<IFlowFormRepository>();
        return new PublishFlowDefinitionCommandHandler(repository,
            Substitute.For<IWorkflowDefinitionSemanticValidator>(), forms,
            new WorkflowFormPublishService(forms, TimeProvider.System, [], Substitute.For<IBillCodeGenerator>()),
            Substitute.For<ICurrentUser>(), Timer());
    }

    private static WorkflowTimerStartService Timer()
        => new(Substitute.For<IFlowEngineRepository>(), TimeProvider.System,
            Options.Create(new DisplayOptions()), NullLogger<WorkflowTimerStartService>.Instance);
}
