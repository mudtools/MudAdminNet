using Microsoft.Extensions.Options;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 工作流历史清理的保留期语义（<c>Retention</c> 节）：<c>≤0</c> 表示不清理。
/// 回归点：旧实现直接用 <c>now.AddDays(-0)</c> 当截止时间，配 0 等于"一次清空全部历史"。
/// </summary>
public sealed class WorkflowRetentionCleanupTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 3, 50, 0, DateTimeKind.Utc);

    [Fact]
    public async Task 两项保留期都非正时应跳过清理()
    {
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        var handler = CreateHandler(repository, triggerRecordDays: 0, eventWaitDays: -1);

        Assert.Equal(0, await handler.Handle(new CleanupWorkflowHistoryCommand(), CancellationToken.None));
        await repository.DidNotReceiveWithAnyArgs()
            .CleanupTriggerRecordsAsync(default, default, default);
        await repository.DidNotReceiveWithAnyArgs()
            .CleanupTriggerDeliveriesAsync(default, default, default);
        await repository.DidNotReceiveWithAnyArgs()
            .CleanupEventWaitsAsync(default, default, default);
    }

    [Fact]
    public async Task 仅事件等待保留期为非正时只清理触发记录()
    {
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        var handler = CreateHandler(repository, triggerRecordDays: 90, eventWaitDays: 0);

        await handler.Handle(new CleanupWorkflowHistoryCommand(), CancellationToken.None);

        await repository.Received(1).CleanupTriggerRecordsAsync(Now.AddDays(-90), 500, Arg.Any<CancellationToken>());
        await repository.Received(1).CleanupTriggerDeliveriesAsync(Now.AddDays(-90), 500, Arg.Any<CancellationToken>());
        await repository.DidNotReceiveWithAnyArgs().CleanupEventWaitsAsync(default, default, default);
    }

    [Fact]
    public async Task 仅触发记录保留期为非正时只清理事件等待()
    {
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        var handler = CreateHandler(repository, triggerRecordDays: -5, eventWaitDays: 30);

        await handler.Handle(new CleanupWorkflowHistoryCommand(), CancellationToken.None);

        await repository.DidNotReceiveWithAnyArgs().CleanupTriggerRecordsAsync(default, default, default);
        await repository.DidNotReceiveWithAnyArgs().CleanupTriggerDeliveriesAsync(default, default, default);
        await repository.Received(1).CleanupEventWaitsAsync(Now.AddDays(-30), 500, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 两项保留期都为正时应按各自截止时间清理()
    {
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        var handler = CreateHandler(repository, triggerRecordDays: 90, eventWaitDays: 30);

        await handler.Handle(new CleanupWorkflowHistoryCommand(), CancellationToken.None);

        await repository.Received(1).CleanupTriggerRecordsAsync(Now.AddDays(-90), 500, Arg.Any<CancellationToken>());
        await repository.Received(1).CleanupEventWaitsAsync(Now.AddDays(-30), 500, Arg.Any<CancellationToken>());
    }

    private static CleanupWorkflowHistoryCommandHandler CreateHandler(IWorkflowIntegrationRepository repository,
        int triggerRecordDays, int eventWaitDays)
        => new(repository,
            Options.Create(new RetentionOptions
            {
                WorkflowTriggerRecordDays = triggerRecordDays,
                WorkflowEventWaitDays = eventWaitDays
            }),
            new FixedTimeProvider(Now));
}
