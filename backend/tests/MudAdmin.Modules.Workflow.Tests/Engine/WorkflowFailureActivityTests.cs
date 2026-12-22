using System.Diagnostics;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Diagnostics;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Modules.Workflow.Tests.Testing;

namespace MudAdmin.Modules.Workflow.Tests.Engine;

/// <summary>
/// 工作流失败链路可观测测试（docs/PRD/可观测性-Bug修复与功能完善方案.md WP5）：
/// 四个 Activity 入口在业务异常下标记 Error 并原样抛出；用户主动取消不标 Error；
/// 触发器执行记录产生 workflow.trigger.execute 且失败标 Error、成功/忽略结果标签闭合。
/// </summary>
public sealed class WorkflowFailureActivityTests
{
    private const string SourceName = TelemetryNames.WorkflowActivitySource;

    [Fact]
    public async Task 人工发起校验失败应标记Error并抛出()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        var loader = new WorkflowStartContextLoader(definitions,
            new WorkflowDefinitionStartGuard(definitions), Substitute.For<IFlowEngineRepository>(),
            Substitute.For<IWorkflowStartAuthorizer>(), Substitute.For<ICurrentUser>());
        using var recorder = new WorkflowActivityRecorder();

        await Assert.ThrowsAsync<DomainException>(() =>
            loader.LoadHumanStartPlanAsync(new FlowStartBo(), null, CancellationToken.None));

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.instance.start");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public async Task 人工发起被取消不应标记Error()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns<Task<FlowDefinition?>>(_ => Task.FromException<FlowDefinition?>(
                new OperationCanceledException()));
        var loader = new WorkflowStartContextLoader(definitions,
            new WorkflowDefinitionStartGuard(definitions), Substitute.For<IFlowEngineRepository>(),
            Substitute.For<IWorkflowStartAuthorizer>(), Substitute.For<ICurrentUser>());
        using var recorder = new WorkflowActivityRecorder();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            loader.LoadHumanStartPlanAsync(new FlowStartBo { BusinessId = "b1", DefinitionId = 1 }, null, cts.Token));

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.instance.start");
        Assert.Equal(ActivityStatusCode.Unset, activity.Status);
    }

    [Fact]
    public async Task 触发器发起参数非法应标记Error并抛出()
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        var service = new WorkflowAutoStartService(Substitute.For<IFlowEngineRepository>(), definitions,
            new WorkflowDefinitionStartGuard(definitions), null!, null!, null!,
            Substitute.For<ICurrentUser>(), TimeProvider.System);
        using var recorder = new WorkflowActivityRecorder();

        await Assert.ThrowsAsync<DomainException>(() =>
            service.StartFromTriggerAsync(null!, " ", null, 1, "test", CancellationToken.None));

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.instance.trigger_start");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public async Task 事件等待记录缺失应标记Error并抛出()
    {
        var runtime = Substitute.For<IFlowEngineRepository>();
        runtime.GetEventWaitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns((FlowEventWait?)null);
        var service = new WorkflowEventWaitService(Substitute.For<IFlowDefinitionRepository>(), runtime,
            null!, null!, null!, null!, null!, TimeProvider.System,
            Options.Create(new DisplayOptions()), NullLogger<WorkflowEventWaitService>.Instance);
        using var recorder = new WorkflowActivityRecorder();

        await Assert.ThrowsAsync<DomainException>(() => service.FireAsync(1, null, CancellationToken.None));

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.event.fire");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public async Task 办理链路异常应标记Error且不吞异常()
    {
        var service = new WorkflowTaskCompletionService(Substitute.For<IFlowDefinitionRepository>(),
            Substitute.For<IFlowEngineRepository>(), null!, null!, null!, TimeProvider.System);
        using var recorder = new WorkflowActivityRecorder();

        await Assert.ThrowsAnyAsync<Exception>(() => service.CompleteAsync(new FlowCompleteBo(), CancellationToken.None));

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.task.complete");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public void 异常边界统一入口应区分失败与主动取消()
    {
        using var recorder = new WorkflowActivityRecorder();

        var failed = WorkflowTelemetry.StartActivity("unit.failed")!;
        WorkflowTelemetry.MarkFailed(failed, new InvalidOperationException("boom"), CancellationToken.None);
        Assert.Equal(ActivityStatusCode.Error, failed.Status);

        var canceled = WorkflowTelemetry.StartActivity("unit.canceled")!;
        WorkflowTelemetry.MarkFailed(canceled, new OperationCanceledException(), new CancellationToken(true));
        Assert.Equal(ActivityStatusCode.Unset, canceled.Status);
    }

    [Fact]
    public async Task 触发器执行失败应产生独立Activity并标记Error()
    {
        var record = new FlowTriggerRecord
        {
            Id = 1,
            TriggerId = 2,
            SourceType = "retry",
            Status = FlowTriggerRecord.StatusFailed,
            DedupeKey = "d1"
        };
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        repository.ListDueRetryRecordsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([record]);
        repository.GetRecordAsync(1, Arg.Any<CancellationToken>()).Returns(record);
        repository.TryClaimRecordAsync(1, Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var mediator = Substitute.For<Mediator.IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<ExecuteWorkflowTriggerRecordCommand>(), Arg.Any<CancellationToken>()),
            _ => throw new InvalidOperationException("boom"));
        var dispatcher = CreateDispatcher(repository, mediator);
        using var recorder = new WorkflowActivityRecorder();

        await dispatcher.RetryFailedRecordsAsync(DateTime.UtcNow, CancellationToken.None);

        var activity = Assert.Single(recorder.Stopped, item => item.DisplayName == "workflow.trigger.execute");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal("failed", activity.GetTagItem("workflow.trigger.result"));
        Assert.Equal("retry", activity.GetTagItem("workflow.trigger.source"));
        Assert.Equal(1L, activity.GetTagItem("workflow.trigger.record_id"));
    }

    [Fact]
    public async Task 触发器执行成功与忽略应写入闭合结果标签()
    {
        var pending = new FlowTriggerRecord { Id = 1, TriggerId = 2, SourceType = "timer", Status = FlowTriggerRecord.StatusPending, DedupeKey = "d1" };
        var pendingIgnored = new FlowTriggerRecord { Id = 2, TriggerId = 2, SourceType = "timer", Status = FlowTriggerRecord.StatusPending, DedupeKey = "d2" };
        var success = new FlowTriggerRecord { Id = 1, TriggerId = 2, SourceType = "timer", Status = FlowTriggerRecord.StatusSuccess, DedupeKey = "d1" };
        var ignored = new FlowTriggerRecord { Id = 2, TriggerId = 2, SourceType = "timer", Status = FlowTriggerRecord.StatusIgnored, DedupeKey = "d2" };
        var repository = Substitute.For<IWorkflowIntegrationRepository>();
        repository.ListDueRetryRecordsAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([pending, pendingIgnored]);
        var fetched = new Dictionary<long, int>();
        repository.GetRecordAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var id = call.Arg<long>();
            fetched.TryGetValue(id, out var times);
            fetched[id] = times + 1;
            return times switch
            {
                0 when id == 1 => pending,
                0 => pendingIgnored,
                _ when id == 1 => success,
                _ => ignored
            };
        });
        repository.TryClaimRecordAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<DateTime>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        var mediator = Substitute.For<Mediator.IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<ExecuteWorkflowTriggerRecordCommand>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<bool>(true));
        var dispatcher = CreateDispatcher(repository, mediator);
        using var recorder = new WorkflowActivityRecorder();

        await dispatcher.RetryFailedRecordsAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(["success", "ignored"], recorder.Stopped
            .Where(item => item.DisplayName == "workflow.trigger.execute")
            .Select(item => item.GetTagItem("workflow.trigger.result"))
            .ToList());
    }

    private static WorkflowTriggerDispatcher CreateDispatcher(IWorkflowIntegrationRepository repository,
        Mediator.IMediator mediator)
        => new(repository, Substitute.For<IFlowDefinitionRepository>(), null!, null!,
            Options.Create(new WorkflowIntegrationOptions()), TimeProvider.System, mediator,
            NullLogger<WorkflowTriggerDispatcher>.Instance);

    /// <summary>订阅工作流 ActivitySource，保存已停止的 Activity 供状态/标签断言。</summary>
    private sealed class WorkflowActivityRecorder : IDisposable
    {
        private readonly ActivityListener _listener = new();
        private readonly object _gate = new();

        public List<Activity> Stopped { get; } = [];

        public WorkflowActivityRecorder()
        {
            _listener.ShouldListenTo = source => source.Name == SourceName;
            _listener.Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded;
            _listener.ActivityStopped = activity =>
            {
                lock (_gate)
                {
                    Stopped.Add(activity);
                }
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public void Dispose() => _listener.Dispose();
    }
}
