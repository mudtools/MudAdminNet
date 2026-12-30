using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Commands;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 叫停命令处理：CAS 唯一权威迁移、挂起态补写 run_cancelled、运行态交执行端补写、非活动状态无副作用。
/// </summary>
public sealed class AiWorkflowRunCommandsTests
{
    [Fact]
    public async Task 叫停挂起中运行应成功并补写一次run_cancelled()
    {
        var (runs, events) = CreateDependencies();
        runs.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiWorkflowRun?>(NewRun(AiWorkflowRunStatuses.WaitingForUser,
                currentNodeId: "node-1")));
        runs.TryCancelAsync(7, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await CreateHandler(runs, events).Handle(new CancelAiWorkflowRunCommand(7),
            CancellationToken.None);

        Assert.True(result.Cancelled, $"status={result.Status} code={result.ErrorCode}");
        Assert.Equal(AiWorkflowRunStatuses.Cancelled, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, result.ErrorCode);
        await events.Received(1).AppendAsync(
            Arg.Is<AiExecutionEventWrite>(write => write.RunId == 7
                && write.EventType == AiExecutionEventTypes.RunCancelled
                && write.NodeId == "node-1"
                && write.PayloadJson.Contains(AiOrchestrationRunCodes.ExecutionCancelled)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 叫停运行中运行应成功且不写事件交由执行端补写()
    {
        var (runs, events) = CreateDependencies();
        runs.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiWorkflowRun?>(NewRun(AiWorkflowRunStatuses.Running)));
        runs.TryCancelAsync(7, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await CreateHandler(runs, events).Handle(new CancelAiWorkflowRunCommand(7),
            CancellationToken.None);

        Assert.True(result.Cancelled);
        await events.DidNotReceiveWithAnyArgs().AppendAsync(default!, default);
    }

    [Theory]
    [InlineData(AiWorkflowRunStatuses.Pending)]
    [InlineData(AiWorkflowRunStatuses.Succeeded)]
    [InlineData(AiWorkflowRunStatuses.Failed)]
    [InlineData(AiWorkflowRunStatuses.NeedsAttention)]
    [InlineData(AiWorkflowRunStatuses.Cancelled)]
    public async Task 叫停非活动状态应返回当前状态且不触发CAS(string status)
    {
        var (runs, events) = CreateDependencies();
        runs.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiWorkflowRun?>(NewRun(status)));

        var result = await CreateHandler(runs, events).Handle(new CancelAiWorkflowRunCommand(7),
            CancellationToken.None);

        Assert.False(result.Cancelled);
        Assert.Equal(status, result.Status);
        await runs.DidNotReceiveWithAnyArgs().TryCancelAsync(default, default, default);
        await events.DidNotReceiveWithAnyArgs().AppendAsync(default!, default);
    }

    [Fact]
    public async Task 并发叫停只允许一方写run_cancelled事件()
    {
        var (runs, events) = CreateDependencies();
        var running = NewRun(AiWorkflowRunStatuses.WaitingForUser, currentNodeId: "node-1");
        runs.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiWorkflowRun?>(running),
                Task.FromResult<SysAiWorkflowRun?>(running),
                Task.FromResult<SysAiWorkflowRun?>(NewRun(AiWorkflowRunStatuses.Cancelled)));
        runs.TryCancelAsync(7, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true, false);
        var handler = CreateHandler(runs, events);

        var first = await handler.Handle(new CancelAiWorkflowRunCommand(7), CancellationToken.None);
        var second = await handler.Handle(new CancelAiWorkflowRunCommand(7), CancellationToken.None);

        Assert.True(first.Cancelled);
        Assert.False(second.Cancelled);
        Assert.Equal(AiWorkflowRunStatuses.Cancelled, second.Status);
        await events.Received(1).AppendAsync(Arg.Any<AiExecutionEventWrite>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 叫停不存在运行应抛业务异常()
    {
        var (runs, events) = CreateDependencies();
        runs.GetAsync(9, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiWorkflowRun?>(null));

        await Assert.ThrowsAsync<AiChatException>(async () =>
            await CreateHandler(runs, events).Handle(new CancelAiWorkflowRunCommand(9), CancellationToken.None));
    }

    private static (IAiWorkflowRunStore Runs, IExecutionEventStore Events) CreateDependencies()
        => (Substitute.For<IAiWorkflowRunStore>(), Substitute.For<IExecutionEventStore>());

    private static CancelAiWorkflowRunCommandHandler CreateHandler(IAiWorkflowRunStore runs,
        IExecutionEventStore events)
        => new(runs, events, TimeProvider.System);

    private static SysAiWorkflowRun NewRun(string status, string? currentNodeId = null)
        => new()
        {
            Id = 7,
            RunKey = "run-key",
            Status = status,
            CurrentNodeId = currentNodeId
        };
}
