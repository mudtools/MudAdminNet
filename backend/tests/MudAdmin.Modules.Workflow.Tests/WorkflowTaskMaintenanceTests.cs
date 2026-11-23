using NSubstitute;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Jobs;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>催办（源 urgeTask → MessageService 站内消息）</summary>
public class WorkflowUrgeServiceTests
{
    [Fact]
    public async Task 催办_应把消息投递给全部待办办理人()
    {
        var repository = Substitute.For<IFlowEngineRepository>();
        var messages = Substitute.For<IMessageService>();
        repository.GetUsersAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new FlowUser { Type = WorkflowUserType.Approver, ProcessedBy = "101", Associated = 7 },
                new FlowUser { Type = WorkflowUserType.Transfer, ProcessedBy = "102", Associated = 7 },
                new FlowUser { Type = WorkflowUserType.Copy, ProcessedBy = "103", Associated = 7 }
            ]);

        var service = new WorkflowUrgeService(repository, messages);
        var sent = await service.UrgeAsync([7L], "请尽快审批", default);

        Assert.Equal(2, sent);
        await messages.Received(1).PublishMessageAsync(
            Arg.Is<IReadOnlyList<long>>(ids => ids.Count == 2 && ids.Contains(101) && ids.Contains(102)),
            Arg.Is<PushPayload>(payload => payload.Message == "请尽快审批"
                                           && payload.Source == PushSource.Workflow
                                           && payload.Path == WorkflowConstants.TaskWaitingPath),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 催办_无办理人返回零()
    {
        var repository = Substitute.For<IFlowEngineRepository>();
        var messages = Substitute.For<IMessageService>();
        repository.GetUsersAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var sent = await new WorkflowUrgeService(repository, messages).UrgeAsync([7L], null, default);

        Assert.Equal(0, sent);
        await messages.DidNotReceiveWithAnyArgs().PublishMessageAsync(default!, default!, default);
    }

    [Fact]
    public async Task 催办_空任务列表返回零()
    {
        var repository = Substitute.For<IFlowEngineRepository>();
        var messages = Substitute.For<IMessageService>();

        Assert.Equal(0, await new WorkflowUrgeService(repository, messages).UrgeAsync([], null, default));
    }
}

/// <summary>定时事件扫描作业注册（JobWorker 按 Scheduling:Jobs → Type 名匹配执行器）</summary>
public class WorkflowEventTimerJobTests
{
    [Fact]
    public void 作业执行器名与配置一致()
    {
        var attribute = typeof(WorkflowEventTimerJob).GetCustomAttributes(typeof(JobExecutorAttribute), false)
            .Cast<JobExecutorAttribute>()
            .Single();

        Assert.Equal("workflowEventTimer", attribute.Name);
        Assert.Equal("workflow", attribute.Group);
    }
}
