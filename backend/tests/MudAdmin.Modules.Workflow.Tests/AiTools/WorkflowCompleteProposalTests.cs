using Mediator;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Ai;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Tests.Testing;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 审批提案预检与执行（docs/需求说明-03-工作流.md）：
/// 任务归属、动作映射、退回意见、目标节点校验，以及提案主键作为办理幂等键。
/// </summary>
public sealed class WorkflowCompleteProposalTests
{
    private const long TaskId = 501;

    [Fact]
    public async Task taskId精确命中时映射通过动作并产出载荷()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(Task(TaskId)));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "approve", null, null, "session-1"));

        Assert.True(result.CanProceed);
        Assert.Empty(result.Issues);
        Assert.Equal(WorkflowSkipType.Pass, result.Action);
        Assert.Equal("通过", result.ActionLabel);
        Assert.NotNull(result.Payload);
        Assert.Equal(TaskId, result.Payload!.TaskId);
        Assert.Equal(WorkflowSkipType.Pass, result.Payload.SkipType);
    }

    [Fact]
    public async Task businessId唯一命中时复用候选任务的详情()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetWorkflowPendingTaskCandidatesQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<IReadOnlyList<WorkflowTaskCandidateDto>>(
                [new WorkflowTaskCandidateDto(TaskId, "请假流程", "部门主管", "张三的请假")]));
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(Task(TaskId)));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            null, "BILL-1", "reject", "退回重填", null, "session-1"));

        Assert.True(result.CanProceed);
        Assert.Equal(WorkflowSkipType.Reject, result.Payload!.SkipType);
        Assert.Equal("退回重填", result.Payload.Message);
        Assert.Equal("张三的请假", result.BusinessTitle);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "")]
    public async Task 既无taskId也无businessId时拒绝(long? taskId, string? businessId)
    {
        var mediator = Substitute.For<IMediator>();
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            taskId, businessId, "approve", null, null, "session-1"));

        Assert.False(result.CanProceed);
        Assert.Equal(WorkflowProposalCodes.InvalidArguments, result.Issues.Single().Code);
    }

    [Fact]
    public async Task 非法动作与任务不存在不生成载荷()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>((FlowTaskVo?)null));
        var service = new WorkflowCompleteProposalService(mediator);

        var invalid = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "delete", null, null, "session-1"));
        Assert.Equal(WorkflowProposalCodes.InvalidArguments, invalid.Issues.Single().Code);
        Assert.Null(invalid.Payload);

        var missing = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "approve", null, null, "session-1"));
        Assert.Equal(WorkflowProposalCodes.TaskNotFound, missing.Issues.Single().Code);
        Assert.Null(missing.Payload);
    }

    [Fact]
    public async Task taskId越权或不存在时按task_not_found收口()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(
                System.Threading.Tasks.Task.FromException<FlowTaskVo?>(new DomainException("任务不存在！"))));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "approve", null, null, "session-1"));

        Assert.False(result.CanProceed);
        Assert.Equal(WorkflowProposalCodes.TaskNotFound, result.Issues.Single().Code);
        Assert.Null(result.Payload);
    }

    [Fact]
    public async Task businessId多命中返回全部候选且不猜任务()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetWorkflowPendingTaskCandidatesQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<IReadOnlyList<WorkflowTaskCandidateDto>>(
            [
                new WorkflowTaskCandidateDto(501, "请假流程", "部门主管", "张三的请假"),
                new WorkflowTaskCandidateDto(502, "报销流程", "财务", "差旅报销")
            ]));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            null, "BILL-1", "approve", null, null, "session-1"));

        Assert.False(result.CanProceed);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(WorkflowProposalCodes.MultipleTasksFound, issue.Code);
        Assert.Contains("taskId=501", issue.Message, StringComparison.Ordinal);
        Assert.Contains("taskId=502", issue.Message, StringComparison.Ordinal);
        Assert.Null(result.Payload);
        await mediator.DidNotReceive().Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 退回缺意见时拒绝且不查下一节点()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(Task(TaskId)));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "reject", "   ", null, "session-1"));

        Assert.False(result.CanProceed);
        Assert.Equal(WorkflowProposalCodes.InvalidArguments, result.Issues.Single().Code);
        Assert.Null(result.Payload);
        await mediator.DidNotReceive().Send(Arg.Any<GetNextNodeListQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 目标节点不在可选范围内时给出可读拒绝()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(Task(TaskId)));
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetNextNodeListQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<IReadOnlyList<WorkflowNodeVo>>(
                [new WorkflowNodeVo { NodeCode = "node-boss", NodeName = "总经理" }]));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "approve", null, "node-not-exist", "session-1"));

        Assert.False(result.CanProceed);
        Assert.Equal(WorkflowProposalCodes.InvalidArguments, result.Issues.Single().Code);
        Assert.Contains("node-not-exist", result.Issues[0].Message, StringComparison.Ordinal);
        Assert.Null(result.Payload);
    }

    [Fact]
    public async Task 目标节点命中时忽略大小写并回填节点名称()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetFlowTaskQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<FlowTaskVo?>(Task(TaskId)));
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<GetNextNodeListQuery>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<IReadOnlyList<WorkflowNodeVo>>(
                [new WorkflowNodeVo { NodeCode = "node-dealer", NodeName = "部门主管" }]));
        var service = new WorkflowCompleteProposalService(mediator);

        var result = await service.PrepareAsync(new WorkflowCompleteProposalRequest(
            TaskId, null, "approve", null, "NODE-DEALER", "session-1"));

        Assert.True(result.CanProceed);
        Assert.Equal("node-dealer", result.Payload!.TargetNodeCode);
        Assert.Equal("部门主管", result.TargetNodeName);
    }

    [Fact]
    public async Task 执行器把提案主键作为办理幂等键()
    {
        var mediator = Substitute.For<IMediator>();
        CompleteFlowTaskCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<CompleteFlowTaskCommand>(), Arg.Any<CancellationToken>()),
            callInfo =>
            {
                captured = callInfo.Arg<CompleteFlowTaskCommand>();
                return new ValueTask<bool>(true);
            });
        var executor = new CompleteTaskActionExecutor(mediator);

        var result = await executor.ExecuteAsync(9001,
            WorkflowCompletePayload.Serialize(new WorkflowCompleteActionPayload(TaskId, WorkflowSkipType.Pass, null, null)));

        Assert.True(result.Success);
        Assert.NotNull(captured);
        Assert.Equal("9001", captured!.IdempotencyKey);
        Assert.Equal(TaskId, captured.Body.TaskId);
        Assert.Equal(WorkflowSkipType.Pass, captured.Body.SkipType);
        Assert.Null(captured.ExpectedVersion);
        Assert.Equal(AiToolKeys.Business(AiWorkflowToolNames.CompleteTaskProposal), executor.ToolKey);
    }

    [Fact]
    public async Task 办理失败时返回可确认结果而非抛出()
    {
        var mediator = Substitute.For<IMediator>();
        ValueTaskStub.ReturnsFor(
            () => mediator.Send(Arg.Any<CompleteFlowTaskCommand>(), Arg.Any<CancellationToken>()),
            _ => new ValueTask<bool>(false));
        var executor = new CompleteTaskActionExecutor(mediator);

        var result = await executor.ExecuteAsync(9001,
            WorkflowCompletePayload.Serialize(new WorkflowCompleteActionPayload(TaskId, WorkflowSkipType.Reject, "退回", null)));

        Assert.False(result.Success);
        Assert.Contains("已变化", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 缺少提案主键或载荷损坏时显式拒绝执行()
    {
        var executor = new CompleteTaskActionExecutor(Substitute.For<IMediator>());

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await ((IAiToolActionExecutor)executor).ExecuteAsync("{}", CancellationToken.None));
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await executor.ExecuteAsync(9001, "{ 坏载荷", CancellationToken.None));
    }

    private static FlowTaskVo Task(long taskId) => new()
    {
        Id = taskId,
        FlowName = "请假流程",
        BusinessTitle = "张三的请假"
    };
}
