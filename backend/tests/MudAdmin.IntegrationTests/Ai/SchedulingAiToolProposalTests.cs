using System.Text.Json;

using Mediator;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Ai;
using MudAdmin.Ai.Scheduling;
using MudAdmin.Ai.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 调度 C 层提案确认端到端（docs/PRD/调度中心AI工具完善方案.md）：
/// 新建/修改提案的预检拦截、服务端强制暂停态、载荷往返、轮级槽位占用与归还，
/// 以及确认后执行器复用管理端命令的同一条路径。
/// </summary>
[Trait("Category", "Component")]
public sealed class SchedulingAiToolProposalTests
{
    private const string SessionId = "session-scheduling";

    [Fact]
    public async Task 新建提案预检失败不落库且归还轮级槽位()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckAddJobAsync(Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(false,
                [new JobActionIssue("executor_not_open", "执行器未开放自定义调度")], [], []));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeAddCustomJobJsonAsync(Body("任务甲"), scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("executor_not_open", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 新建提案服务端强制暂停态并落库可回读载荷()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckAddJobAsync(Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], ["jobName", "triggerType"], []));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(8101L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        // 模型给出 paused=false：安全阀必须被服务端推翻
        var json = await service.ProposeAddCustomJobJsonAsync(
            Body("任务甲", paused: false), scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(8101L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal(AiPendingActionKinds.SchedulingAddJob,
            document.RootElement.GetProperty("actionKind").GetString());
        Assert.Contains("暂停", document.RootElement.GetProperty("note").GetString(), StringComparison.Ordinal);

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeAddCustomJob), create.ToolKey);
        Assert.Equal(SessionId, create.SessionId);
        Assert.Equal(7, create.UserId);

        var persisted = SchedulingActionPayload.DeserializeMutation(create.PayloadJson)!;
        Assert.Null(persisted.JobId);
        Assert.True(persisted.Body.Paused);
        Assert.Equal("任务甲", persisted.Body.JobName);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        Assert.Equal(AiPendingActionKinds.SchedulingAddJob, pending!.ActionKind);
        using var details = JsonDocument.Parse(pending.DetailsJson!);
        Assert.Equal("add_job", details.RootElement.GetProperty("action").GetString());
        Assert.False(details.RootElement.GetProperty("body").TryGetProperty("jobId", out _));
    }

    [Fact]
    public async Task 新建提案落库失败时归还轮级槽位()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckAddJobAsync(Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], [], []));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<long>(new InvalidOperationException("数据库不可用")));
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeAddCustomJobJsonAsync(Body("任务乙"), scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("scheduling_action_failed", document.RootElement.GetProperty("error").GetString());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task 修改提案ID非法时不进入预检()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        var store = Substitute.For<IAiToolActionStore>();
        var service = CreateService(facade, store);

        var json = await service.ProposeUpdateCustomJobJsonAsync(0, Body("任务甲"),
            AiToolTestBootstrap.CreateScope(SessionId, 7), CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
        await facade.DidNotReceive().PrecheckUpdateJobAsync(Arg.Any<long>(), Arg.Any<CustomJobBo>(),
            Arg.Any<CancellationToken>());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改提案携带任务ID并保留原执行器()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckUpdateJobAsync(Arg.Any<long>(), Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], ["cronExpression"],
                [new DateTimeOffset(2026, 12, 16, 2, 30, 0, TimeSpan.Zero)]));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(8102L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeUpdateCustomJobJsonAsync(515L, Body("任务甲"), scope,
            CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(8102L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal("515", document.RootElement.GetProperty("jobId").GetString());
        Assert.Equal(AiPendingActionKinds.SchedulingUpdateJob,
            document.RootElement.GetProperty("actionKind").GetString());

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeUpdateCustomJob), create.ToolKey);
        var persisted = SchedulingActionPayload.DeserializeMutation(create.PayloadJson)!;
        Assert.Equal(515L, persisted.JobId);
        Assert.True(persisted.Body.Paused);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        using var details = JsonDocument.Parse(pending.DetailsJson!);
        Assert.Equal("update_job", details.RootElement.GetProperty("action").GetString());
        Assert.Equal("515", details.RootElement.GetProperty("jobId").GetString());
        Assert.False(details.RootElement.GetProperty("body").TryGetProperty("jobId", out _));
        Assert.Equal(1, details.RootElement.GetProperty("preview").GetProperty("nextFireTimes").GetArrayLength());
    }

    [Fact]
    public async Task 本轮已有提案时拒绝再次生成新建提案()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckAddJobAsync(Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], [], []));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeAddCustomJobJsonAsync(Body("任务甲"), scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        // 槽位检查发生在预检之后、落库之前：预检是只读动作，仍会执行
        Assert.Equal("proposal_limit_reached", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    /// <summary>确认链路：新建执行器把载荷还原为管理端新增命令（含强制暂停态）。</summary>
    [Fact]
    public async Task 新建提案确认后按管理端新增命令落库()
    {
        var mediator = Substitute.For<IMediator>();
        AddSysJobCommand? sent = null;
        // CA2012：NSubstitute 以“记录调用”方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Do<AddSysJobCommand>(command => sent = command), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(Vo("任务甲")));
#pragma warning restore CA2012
        var executor = new SchedulingAddJobActionExecutor(mediator);

        // 提案阶段已把暂停态强制为 true，确认载荷里携带的就是该安全阀结果
        var body = new CustomJobBo(null, "任务甲", "jobLogClean", "cron", "0 30 2 * * ?", null, "{}",
            null, null, "每日清理", Paused: true);
        var result = await executor.ExecuteAsync(
            SchedulingActionPayload.SerializeMutation(new SchedulingJobMutationPayload(null, body)), CancellationToken.None);

        Assert.True(result.Success);
        await mediator.Received(1).Send(Arg.Any<AddSysJobCommand>(), Arg.Any<CancellationToken>());
        // 执行器写入的是载荷中的暂停态：提案阶段的安全阀在确认阶段同样生效
        var command = sent!;
        Assert.True(command.Body.Paused);
        Assert.Null(command.Body.JobId);
    }

    /// <summary>确认链路：修改执行器必须携带任务 ID，否则拒绝执行。</summary>
    [Fact]
    public async Task 修改提案确认时缺少任务ID应被拒绝()
    {
        var mediator = Substitute.For<IMediator>();
        var executor = new SchedulingUpdateJobActionExecutor(mediator);

        var body = new CustomJobBo(null, "任务甲", "jobLogClean", "cron", "0 30 2 * * ?", null, "{}",
            null, null, "每日清理", Paused: false);
        var result = await executor.ExecuteAsync(
            SchedulingActionPayload.SerializeMutation(new SchedulingJobMutationPayload(null, body)), CancellationToken.None);

        Assert.False(result.Success);
        await mediator.DidNotReceive().Send(Arg.Any<UpdateSysJobCommand>(), Arg.Any<CancellationToken>());
    }

    /// <summary>确认链路：修改执行器按载荷 ID 复用管理端修改命令。</summary>
    [Fact]
    public async Task 修改提案确认后按管理端修改命令落库()
    {
        var mediator = Substitute.For<IMediator>();
        UpdateSysJobCommand? sent = null;
        // CA2012：NSubstitute 以“记录调用”方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Do<UpdateSysJobCommand>(command => sent = command), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(Vo("任务甲")));
#pragma warning restore CA2012
        var executor = new SchedulingUpdateJobActionExecutor(mediator);

        var body = new CustomJobBo(515L, "任务甲", "jobLogClean", "cron", "0 30 2 * * ?", null, "{}",
            null, null, "每日清理", Paused: false);
        var result = await executor.ExecuteAsync(
            SchedulingActionPayload.SerializeMutation(new SchedulingJobMutationPayload(515L, body)),
            CancellationToken.None);

        Assert.True(result.Success);
        await mediator.Received(1).Send(Arg.Any<UpdateSysJobCommand>(), Arg.Any<CancellationToken>());
        Assert.NotNull(sent);
        Assert.Equal(515L, sent!.Body.JobId);
    }

    /// <summary>C1 触发提案：预检失败不占槽位不落库。</summary>
    [Fact]
    public async Task 触发提案预检失败不落库且归还轮级槽位()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync(null, "custom-515", "mudadmin", null, Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(false,
                [new JobActionIssue("not_manageable", "内存模式不可写")], null, null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeTriggerJobJsonAsync(
            null, "custom-515", "mudadmin", null, null, scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("not_manageable", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    /// <summary>C1 触发提案：载荷往返与卡片 preview（任务名 + 下一次计划触发）一致。</summary>
    [Fact]
    public async Task 触发提案落库载荷与预览信息可回读()
    {
        var nextFireTime = new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero);
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync("jobLogClean", null, null, "{\"days\":30}", Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(true, [], "清理调度日志", nextFireTime));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(8201L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var json = await service.ProposeTriggerJobJsonAsync(
            "jobLogClean", null, null, "{\"days\":30}", null, scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(8201L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal(AiPendingActionKinds.SchedulingTrigger,
            document.RootElement.GetProperty("actionKind").GetString());

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeTriggerJob), create.ToolKey);
        var persisted = SchedulingActionPayload.DeserializeTrigger(create.PayloadJson)!;
        Assert.Equal("jobLogClean", persisted.ExecutorName);
        Assert.Equal("{\"days\":30}", persisted.JobParams);
        Assert.Null(persisted.WfContext);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        using var details = JsonDocument.Parse(pending!.DetailsJson!);
        Assert.Equal("trigger", details.RootElement.GetProperty("action").GetString());
        Assert.Equal("清理调度日志",
            details.RootElement.GetProperty("preview").GetProperty("taskDisplayName").GetString());
        Assert.Equal(nextFireTime,
            details.RootElement.GetProperty("preview").GetProperty("nextFireTime").GetDateTimeOffset());
    }

    /// <summary>C2 暂停/恢复提案：动作方向与载荷一致，缺寻址直接拒绝且不调用门面。</summary>
    [Fact]
    public async Task 暂停与恢复提案按动作方向落库()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckPauseAsync(null, "custom-515", "mudadmin", Arg.Any<CancellationToken>())
            .Returns(new JobTargetPrecheckVo(true, [], "任务甲", "PAUSED", true));
        facade.PrecheckResumeAsync(null, "custom-515", "mudadmin", Arg.Any<CancellationToken>())
            .Returns(new JobTargetPrecheckVo(true, [], "任务甲", "NORMAL", false));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(8301L, 8302L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store);
        var pauseScope = AiToolTestBootstrap.CreateScope(SessionId, 7, state);

        var pauseJson = await service.ProposePauseJobJsonAsync(
            "custom-515", "mudadmin", null, pauseScope, CancellationToken.None);
        using var pauseDocument = JsonDocument.Parse(pauseJson);
        Assert.Equal(AiPendingActionKinds.SchedulingPause,
            pauseDocument.RootElement.GetProperty("actionKind").GetString());
        var pausePending = state.TakePending();
        using var pauseDetails = JsonDocument.Parse(pausePending!.DetailsJson!);
        Assert.Equal("pause", pauseDetails.RootElement.GetProperty("action").GetString());
        Assert.Equal("PAUSED",
            pauseDetails.RootElement.GetProperty("preview").GetProperty("triggerState").GetString());
        Assert.True(pauseDetails.RootElement.GetProperty("preview").GetProperty("scheduled").GetBoolean());

        // 下一次模型尝试使用新的轮级作用域实例与新的提案槽位后再生成恢复提案，验证方向切换
        var resumeState = new AiToolProposalState();
        var resumeScope = AiToolTestBootstrap.CreateScope(SessionId, 7, resumeState);
        var resumeJson = await service.ProposeResumeJobJsonAsync(
            "custom-515", "mudadmin", null, resumeScope, CancellationToken.None);
        using var resumeDocument = JsonDocument.Parse(resumeJson);
        Assert.Equal(AiPendingActionKinds.SchedulingResume,
            resumeDocument.RootElement.GetProperty("actionKind").GetString());
        var resumePending = resumeState.TakePending();
        using var resumeDetails = JsonDocument.Parse(resumePending!.DetailsJson!);
        Assert.Equal("resume", resumeDetails.RootElement.GetProperty("action").GetString());

        var creates = store.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync))
            .Select(call => (AiToolActionCreate)call.GetArguments()[0]!)
            .ToList();
        Assert.Equal(2, creates.Count);
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposePauseJob), creates[0].ToolKey);
        Assert.Equal("pause", SchedulingActionPayload.DeserializeTarget(creates[0].PayloadJson)!.Action);
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeResumeJob), creates[1].ToolKey);
        Assert.Equal("resume", SchedulingActionPayload.DeserializeTarget(creates[1].PayloadJson)!.Action);
    }

    /// <summary>C2 缺少寻址信息时直接拒绝，不调用门面也不落库。</summary>
    [Fact]
    public async Task 暂停提案缺少寻址信息时拒绝()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        var store = Substitute.For<IAiToolActionStore>();
        var service = CreateService(facade, store);
        var scope = AiToolTestBootstrap.CreateScope(SessionId, 7);

        var json = await service.ProposePauseJobJsonAsync(null, null, null, scope, CancellationToken.None);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
        await facade.DidNotReceive().PrecheckPauseAsync(
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    /// <summary>确认链路：触发执行器按 JobKey 或执行器名调用调度器对应端口。</summary>
    [Fact]
    public async Task 触发提案确认后按寻址方式调用调度器()
    {
        var scheduler = Substitute.For<IJobScheduler>();
        var byKey = new SchedulingTriggerActionExecutor(scheduler);
        var byKeyPayload = SchedulingActionPayload.SerializeTrigger(
            new SchedulingTriggerActionPayload(null, "custom-515", "mudadmin", "{}", "{\"taskId\":7}"));
        var byKeyResult = await byKey.ExecuteAsync(byKeyPayload, CancellationToken.None);
        Assert.True(byKeyResult.Success);
        await scheduler.Received(1).TriggerByKeyAsync(
            "custom-515", "mudadmin", "{}", "{\"taskId\":7}", Arg.Any<CancellationToken>());
        await scheduler.DidNotReceive().TriggerAsync(
            Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());

        var byName = new SchedulingTriggerActionExecutor(scheduler);
        var byNamePayload = SchedulingActionPayload.SerializeTrigger(
            new SchedulingTriggerActionPayload("jobLogClean", null, null, null));
        var byNameResult = await byName.ExecuteAsync(byNamePayload, CancellationToken.None);
        Assert.True(byNameResult.Success);
        await scheduler.Received(1).TriggerAsync(
            "jobLogClean", null, null, Arg.Any<CancellationToken>());
    }

    /// <summary>确认链路：暂停自定义任务走管理端命令，系统任务回落调度器运行态。</summary>
    [Fact]
    public async Task 暂停提案确认时区分自定义定义与系统任务()
    {
        var repository = Substitute.For<ISysJobRepository>();
        var mediator = Substitute.For<IMediator>();
        PauseSysJobCommand? sent = null;
        // CA2012：NSubstitute 以“记录调用”方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Do<PauseSysJobCommand>(command => sent = command), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(true));
#pragma warning restore CA2012
        var scheduler = Substitute.For<IJobScheduler>();

        var definition = SysJob.Create(515, "任务甲", "jobLogClean", "cron", "0 30 2 * * ?",
            null, "{}", null, null, "每日清理", true);
        repository.GetByKeyAsync("custom-515", Arg.Any<CancellationToken>()).Returns(definition);

        var custom = new SchedulingPauseActionExecutor(repository, mediator, scheduler);
        var customPayload = SchedulingActionPayload.SerializeTarget(
            new SchedulingTargetActionPayload(null, "custom-515", "mudadmin", "pause"));
        var customResult = await custom.ExecuteAsync(customPayload, CancellationToken.None);

        Assert.True(customResult.Success);
        await mediator.Received(1).Send(Arg.Any<PauseSysJobCommand>(), Arg.Any<CancellationToken>());
        Assert.Equal(515L, sent!.JobId);
        await scheduler.DidNotReceive().PauseJobAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        var system = new SchedulingPauseActionExecutor(repository, mediator, scheduler);
        var systemPayload = SchedulingActionPayload.SerializeTarget(
            new SchedulingTargetActionPayload("jobLogClean", null, "mudadmin", "pause"));
        var systemResult = await system.ExecuteAsync(systemPayload, CancellationToken.None);

        Assert.True(systemResult.Success);
        await scheduler.Received(1).PauseJobAsync(
            "jobLogClean", "mudadmin", Arg.Any<CancellationToken>());
        await mediator.Received(1).Send(Arg.Any<PauseSysJobCommand>(), Arg.Any<CancellationToken>());
    }

    private static string Body(string jobName, bool paused = true)
    {
        var name = JsonSerializer.Serialize(jobName);
        return "{\"jobName\":" + name
            + ",\"executorName\":\"jobLogClean\",\"triggerType\":\"cron\","
            + "\"cronExpression\":\"0 30 2 * * ?\",\"jobParams\":\"{}\",\"paused\":"
            + (paused ? "true" : "false") + "}";
    }

    private static CustomJobVo Vo(string jobName) => new(
        "515", $"job-{jobName}", jobName, "jobLogClean", "mudadmin", "每日清理",
        "cron", "0 30 2 * * ?", null, "{}", 3, 5, true, null, null);

    private static SchedulingAiToolService CreateService(ISchedulingAiToolFacade facade,
        IAiToolActionStore store)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = 7,
            Username = "tester",
            Nickname = "测试用户",
            MenuPermission = new HashSet<string> { "monitor:job:list", "monitor:job:add", "monitor:job:edit" }
        });
        return new SchedulingAiToolService([facade], [store], currentUser,
            TimeProvider.System, Options.Create(new AiOptions()));
    }
}
