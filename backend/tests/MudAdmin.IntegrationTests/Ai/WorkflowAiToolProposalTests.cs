using System.Text.Json;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Ai.Tools;
using MudAdmin.Ai.Workflow;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// T6 发起提案工具侧（docs/PRD/工作流AI工具与智能体改造方案.md）：
/// 预检失败不进提案、服务端字段写入载荷、轮级槽位占用与归还。
/// </summary>
[Trait("Category", "Component")]
public sealed class WorkflowAiToolProposalTests
{
    private const string FlowCode = "leave";

    [Fact]
    public async Task 预检失败返回错误码且不占用轮级槽位()
    {
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateStartProposalAsync(Arg.Any<WorkflowStartProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowStartProposalResult(false,
                [new WorkflowProposalIssue(WorkflowProposalCodes.MissingRequiredField, "缺少必填字段：事由")],
                FlowCode, 5, "请假流程", "AI-1", "12", null, "请假申请", "张三",
                Payload: null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.StartProcessProposalJsonAsync(FlowCode,
            "{\"reason\":\"\"}", "[{\"field\":\"reason\",\"quote\":\"我要请假\"}]", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(WorkflowProposalCodes.MissingRequiredField,
            document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 预检通过落库载荷含服务端生成字段并登记待确认提案()
    {
        var payload = new WorkflowStartActionPayload(FlowCode, 5, "12", "AI20261214-abcd-0001",
            null, "请假申请", new Dictionary<string, object?>(), null,
            [new WorkflowVariableSource("reason", "我要请假")], StartOnline: false);
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateStartProposalAsync(Arg.Any<WorkflowStartProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowStartProposalResult(true, [], FlowCode, 5, "请假流程", payload.BusinessId,
                payload.ExpectedRevision!, null, "请假申请", "张三", Payload: payload));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(88L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.StartProcessProposalJsonAsync(FlowCode,
            "{\"reason\":\"家中有事\"}", "[{\"field\":\"reason\",\"quote\":\"我要请假\"}]", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(88L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal(AiPendingActionKinds.WorkflowStart,
            document.RootElement.GetProperty("actionKind").GetString());

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiWorkflowToolNames.StartProcessProposal), create.ToolKey);
        Assert.Equal("session-1", create.SessionId);
        var persisted = WorkflowStartPayload.Deserialize(create.PayloadJson)!;
        Assert.Equal("AI20261214-abcd-0001", persisted.BusinessId);
        Assert.Equal("12", persisted.ExpectedRevision);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        Assert.Equal(AiPendingActionKinds.WorkflowStart, pending!.ActionKind);
        using var details = JsonDocument.Parse(pending.DetailsJson!);
        Assert.Equal("请假流程", details.RootElement.GetProperty("flowName").GetString());
        Assert.Equal("张三", details.RootElement.GetProperty("sponsorName").GetString());
        Assert.Single(details.RootElement.GetProperty("variableSources").EnumerateArray());
    }

    [Fact]
    public async Task 本轮已有提案时拒绝再次生成()
    {
        var payload = new WorkflowStartActionPayload(FlowCode, 5, "12", "AI-1", null, "请假申请",
            new Dictionary<string, object?>(), null, [], StartOnline: false);
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateStartProposalAsync(Arg.Any<WorkflowStartProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowStartProposalResult(true, [], FlowCode, 5, "请假流程", payload.BusinessId,
                payload.ExpectedRevision!, null, "请假申请", "张三", Payload: payload));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.StartProcessProposalJsonAsync(FlowCode, "{}", "[]", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("proposal_limit_reached", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 审批提案预检失败返回错误码且不占用轮级槽位()
    {
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateCompleteProposalAsync(Arg.Any<WorkflowCompleteProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowCompleteProposalResult(false,
                [new WorkflowProposalIssue(WorkflowProposalCodes.TaskNotFound, "待办不存在、已办理或当前用户无权查看")],
                0, string.Empty, string.Empty, string.Empty, string.Empty, null, null, null, null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.CompleteTaskProposalJsonAsync(501, null, "approve", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(WorkflowProposalCodes.TaskNotFound, document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 业务单号多命中优先提示明确任务而非猜一个()
    {
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateCompleteProposalAsync(Arg.Any<WorkflowCompleteProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowCompleteProposalResult(false,
                [
                    new WorkflowProposalIssue(WorkflowProposalCodes.TaskNotFound, "待办不存在、已办理或当前用户无权查看"),
                    new WorkflowProposalIssue(WorkflowProposalCodes.MultipleTasksFound, "businessId 命中多条待办，请让用户明确后再提案")
                ],
                0, string.Empty, string.Empty, string.Empty, string.Empty, null, null, null, null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.CompleteTaskProposalJsonAsync(null, "BILL-1", "approve", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(WorkflowProposalCodes.MultipleTasksFound,
            document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 审批提案通过时落库映射后的动作与目标节点并登记待确认()
    {
        var payload = new WorkflowCompleteActionPayload(501, WorkflowSkipType.Reject, "退回重填", "node-dealer");
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateCompleteProposalAsync(Arg.Any<WorkflowCompleteProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowCompleteProposalResult(true, [], 501, "请假流程", "张三的请假",
                WorkflowSkipType.Reject, "退回", "退回重填", "node-dealer", "部门主管", Payload: payload));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(89L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-2", 7, state);

        var json = await service.CompleteTaskProposalJsonAsync(501, null, "reject", "退回重填",
            "node-dealer", scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(89L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal(AiPendingActionKinds.WorkflowComplete,
            document.RootElement.GetProperty("actionKind").GetString());
        Assert.Equal(501, document.RootElement.GetProperty("taskId").GetInt64());

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiWorkflowToolNames.CompleteTaskProposal), create.ToolKey);
        Assert.Equal("session-2", create.SessionId);
        Assert.Equal(7, create.UserId);
        var persisted = WorkflowCompletePayload.Deserialize(create.PayloadJson)!;
        Assert.Equal(WorkflowSkipType.Reject, persisted.SkipType);
        Assert.Equal("退回重填", persisted.Message);
        Assert.Equal("node-dealer", persisted.TargetNodeCode);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        Assert.Equal(AiPendingActionKinds.WorkflowComplete, pending!.ActionKind);
        using var details = JsonDocument.Parse(pending.DetailsJson!);
        Assert.Equal("退回", details.RootElement.GetProperty("actionLabel").GetString());
        Assert.Equal("部门主管", details.RootElement.GetProperty("targetNode").GetString());
    }

    [Fact]
    public async Task 退回缺意见时工具层不生成提案()
    {
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateCompleteProposalAsync(Arg.Any<WorkflowCompleteProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowCompleteProposalResult(false,
                [new WorkflowProposalIssue(WorkflowProposalCodes.InvalidArguments, "退回必须填写审批意见")],
                501, "请假流程", "张三的请假", WorkflowSkipType.Reject, "退回", null, null, null, null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.CompleteTaskProposalJsonAsync(501, null, "reject", "   ", null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(WorkflowProposalCodes.InvalidArguments,
            document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 本轮已有提案时拒绝再次生成审批提案()
    {
        var payload = new WorkflowCompleteActionPayload(501, WorkflowSkipType.Pass, null, null);
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        facade.CreateCompleteProposalAsync(Arg.Any<WorkflowCompleteProposalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowCompleteProposalResult(true, [], 501, "请假流程", "张三的请假",
                WorkflowSkipType.Pass, "通过", null, null, null, Payload: payload));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope("session-1", 1, state);

        var json = await service.CompleteTaskProposalJsonAsync(501, null, "approve", null, null,
            scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("proposal_limit_reached", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    private static WorkflowAiToolService CreateService(IWorkflowAiToolFacade facade,
        IAiToolActionStore store)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser { UserId = 1, Username = "tester", Nickname = "测试用户" });
        return new WorkflowAiToolService([facade], [store], currentUser, TimeProvider.System,
            Options.Create(new AiOptions()));
    }
}
