using System.Text.Json;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Scheduling;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Scheduling;

/// <summary>
/// 调度 AI 工具层（docs/需求说明-05-AI.md）：
/// 端口可选装配、只读结果预算收敛与截断、异常摘要化，以及 C 层提案的预检落库与轮级槽位语义。
/// </summary>
public sealed class SchedulingAiToolServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void 未装配端口时工具不可用且不登记任何写工具()
    {
        var service = new SchedulingAiToolService([], [], Substitute.For<ICurrentUser>(),
            TimeProvider.System, Options.Create(new AiOptions()));

        Assert.False(service.Available);
        Assert.False(service.CanReadJob);
        Assert.False(service.CanReadJobLog);
        Assert.False(service.CanTrigger);
        Assert.False(service.CanPause);
        Assert.False(service.CanResume);
        Assert.False(service.CanAddJob);
        Assert.False(service.CanUpdateJob);
    }

    [Fact]
    public async Task 端口抛错时翻译为可读错误JSON而不是抛给模型()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetOverviewAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("调度器未启动"));
        var service = CreateService(facade);

        var json = await service.GetSchedulingOverviewJsonAsync(24, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("scheduling_unavailable", document.RootElement.GetProperty("error").GetString());
        Assert.Contains("调度器未启动", document.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A4A5A7读模型异常均翻译为scheduling_unavailable()
    {
        var logId = 7L;
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobDiagnosisAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("诊断读模型不可用"));
        facade.GetJobExecutionDetailAsync(logId, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("详情读模型不可用"));
        facade.GetMisfireRecordsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<DateTime?>(),
                Arg.Any<DateTime?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("日志读模型不可用"));
        var service = CreateService(facade);

        var diagnosis = await service.DiagnoseJobFailureJsonAsync("job-a", null, 24, CancellationToken.None);
        var detail = await service.GetJobExecutionDetailJsonAsync(logId, 0, 100, CancellationToken.None);
        var misfire = await service.QueryMisfireRecordsJsonAsync(null, null, null, null, 20, CancellationToken.None);

        foreach (var json in new[] { diagnosis, detail, misfire })
        {
            using var document = JsonDocument.Parse(json);
            Assert.Equal("scheduling_unavailable", document.RootElement.GetProperty("error").GetString());
        }
    }

    [Theory]
    [InlineData(0, 24)]
    [InlineData(-5, 24)]
    [InlineData(1, 1)]
    [InlineData(9999, 168)]
    public async Task A1统计窗口应收敛到合法区间(int requested, int expected)
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetOverviewAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(BuildOverview());
        var service = CreateService(facade);

        _ = await service.GetSchedulingOverviewJsonAsync(requested, CancellationToken.None);

        await facade.Received(1).GetOverviewAsync(expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A2清单超量时截断并给出收窄提示()
    {
        var jobs = Enumerable.Range(0, 51)
            .Select(index => BuildJob($"job-{index:D2}"))
            .ToList();
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobListAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<bool?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(jobs);
        var service = CreateService(facade);

        var json = await service.QueryJobListJsonAsync(null, null, null, null, true, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(51, document.RootElement.GetProperty("total").GetInt32());
        Assert.True(document.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(50, document.RootElement.GetProperty("items").GetArrayLength());
        Assert.Contains("截断", document.RootElement.GetProperty("hint").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A3页码页大小收敛且消息异常摘要化()
    {
        var log = new SysJobLogVo(
            7,
            "job-a",
            "mudadmin",
            "job-a",
            "{\"k\":\"v\"}",
            "1",
            new string('消', 500),
            "System.Exception: 首行异常\n   在 Foo.Bar() 位置",
            Now.UtcDateTime,
            Now.AddSeconds(2).UtcDateTime,
            2000)
        {
            LogType = "execution"
        };
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobLogsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<DateTime?>(), Arg.Any<DateTime?>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(PageResult.Build([log], total: 1));
        var service = CreateService(facade);

        var json = await service.QueryJobLogsJsonAsync(null, null, null, null, null, null, null,
            page: 0, pageSize: 999, CancellationToken.None);

        await facade.Received(1).GetJobLogsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<DateTime?>(), Arg.Any<DateTime?>(), Arg.Any<string?>(), 1, 20,
            Arg.Any<CancellationToken>());

        using var document = JsonDocument.Parse(json);
        var row = document.RootElement.GetProperty("rows")[0];
        var message = row.GetProperty("jobMessage").GetString()!;
        Assert.EndsWith("…", message, StringComparison.Ordinal);
        Assert.True(message.Length <= 201, $"消息摘要长度 {message.Length} 超出上限");

        var exceptionSummary = row.GetProperty("exceptionSummary").GetString()!;
        Assert.StartsWith("System.Exception:", exceptionSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("Foo.Bar", exceptionSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A4任务名为空返回稳定错误码()
    {
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>());

        var json = await service.DiagnoseJobFailureJsonAsync("  ", null, 24, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task A5非法日志ID直接拒绝(long jobLogId)
    {
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>());

        var json = await service.GetJobExecutionDetailJsonAsync(jobLogId, 0, 100, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A5日志不存在返回log_not_found()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobExecutionDetailAsync(Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((JobExecutionDetailVo?)null);
        var service = CreateService(facade);

        var json = await service.GetJobExecutionDetailJsonAsync(1, offset: 0, maxChars: 10, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("log_not_found", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A5分段续读参数收敛到硬上限()
    {
        var detail = new JobExecutionDetailVo(3, "job-a", "任务甲", "{}", "1", "msg", "正文",
            Now.UtcDateTime, null, 1, "execution", NextOffset: 500, Truncated: false);
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobExecutionDetailAsync(Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(detail);
        var service = CreateService(facade);

        _ = await service.GetJobExecutionDetailJsonAsync(3, offset: -10, maxChars: 9_999_999,
            CancellationToken.None);

        await facade.Received(1).GetJobExecutionDetailAsync(3, 0, 8000, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task B3预览条数收敛到上限()
    {
        var plan = new SchedulePlanExplanationDto("cron", "0 0 3 * * ?", true, [], "说明");
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.ExplainTriggerPlanAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int>(),
                Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(plan);
        var service = CreateService(facade);

        _ = await service.ExplainTriggerPlanJsonAsync("cron", "0 0 3 * * ?", null, count: 999, null,
            CancellationToken.None);

        facade.Received(1).ExplainTriggerPlanAsync("cron", "0 0 3 * * ?", null, 10, null,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task B3空触发类型返回invalid_arguments()
    {
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>());

        var json = await service.ExplainTriggerPlanJsonAsync(" ", null, null, 5, null, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task B2缺少寻址条件时返回invalid_arguments()
    {
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>());

        var json = await service.GetCustomJobDefinitionJsonAsync(null, null, "  ", CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task C1预检失败不落库且不占用轮级槽位()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(false,
                [new JobActionIssue("task_not_found", "找不到任务")], null, null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state);
        var scope = CreateScope("session-1", state: state);

        var json = await service.ProposeTriggerJobJsonAsync("no_such_job", null, null, null, null,
            scope, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("task_not_found", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public async Task C1预检通过落库载荷可反序列化且登记待确认提案()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync("job-a", null, null, "{\"x\":1}", Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(true, [], "任务甲", Now.AddMinutes(5)));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(88L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state);
        var scope = CreateScope("session-1", 7, state);

        var json = await service.ProposeTriggerJobJsonAsync("job-a", null, null, "{\"x\":1}",
            "{\"taskId\":9}", scope, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(88L, document.RootElement.GetProperty("proposalId").GetInt64());
        Assert.Equal(AiPendingActionKinds.SchedulingTrigger,
            document.RootElement.GetProperty("actionKind").GetString());

        var created = store.ReceivedCalls().Single(call =>
            call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync));
        var create = (AiToolActionCreate)created.GetArguments()[0]!;
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeTriggerJob), create.ToolKey);
        Assert.Equal("session-1", create.SessionId);
        Assert.Equal(7, create.UserId);
        var payload = SchedulingActionPayload.DeserializeTrigger(create.PayloadJson)!;
        Assert.Equal("job-a", payload.ExecutorName);
        Assert.Equal("{\"x\":1}", payload.JobParams);
        Assert.Equal("{\"taskId\":9}", payload.WfContext);

        var pending = state.TakePending();
        Assert.NotNull(pending);
        Assert.Equal(AiPendingActionKinds.SchedulingTrigger, pending!.ActionKind);
        using var details = JsonDocument.Parse(pending.DetailsJson!);
        Assert.Equal("trigger", details.RootElement.GetProperty("action").GetString());
        Assert.Equal("{\"taskId\":9}", details.RootElement.GetProperty("wfContext").GetString());
        Assert.Equal("任务甲",
            details.RootElement.GetProperty("preview").GetProperty("taskDisplayName").GetString());
    }

    [Fact]
    public async Task C2暂停与恢复同一预检口径且动作方向不同()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckPauseAsync(null, "custom-9", "mudadmin", Arg.Any<CancellationToken>())
            .Returns(new JobTargetPrecheckVo(true, [], "任务甲", "NORMAL", true));
        facade.PrecheckResumeAsync(null, "custom-9", "mudadmin", Arg.Any<CancellationToken>())
            .Returns(new JobTargetPrecheckVo(true, [], "任务甲", "PAUSED", true));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(1L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state,
            permissions: [MonitorJobPermissionCodes.Pause, MonitorJobPermissionCodes.Resume]);
        var pauseScope = CreateScope("session-2", state: state);

        var pauseJson = await service.ProposePauseJobJsonAsync("custom-9", "mudadmin", null,
            pauseScope, CancellationToken.None);
        // 每次模型尝试使用新的提案槽位（旧轮级字段已由尝试级作用域取代）
        var resumeScope = CreateScope("session-2");
        var resumeJson = await service.ProposeResumeJobJsonAsync("custom-9", "mudadmin", null,
            resumeScope, CancellationToken.None);

        using var pause = JsonDocument.Parse(pauseJson);
        Assert.Equal(AiPendingActionKinds.SchedulingPause, pause.RootElement.GetProperty("actionKind").GetString());
        Assert.Equal("NORMAL", pause.RootElement.GetProperty("triggerState").GetString());

        using var resume = JsonDocument.Parse(resumeJson);
        Assert.Equal(AiPendingActionKinds.SchedulingResume, resume.RootElement.GetProperty("actionKind").GetString());

        var calls = store.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync))
            .Select(call => (AiToolActionCreate)call.GetArguments()[0]!)
            .ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposePauseJob), calls[0].ToolKey);
        Assert.Equal("pause", SchedulingActionPayload.DeserializeTarget(calls[0].PayloadJson)!.Action);
        Assert.Equal(AiToolKeys.Business(AiSchedulingToolNames.ProposeResumeJob), calls[1].ToolKey);
        Assert.Equal("resume", SchedulingActionPayload.DeserializeTarget(calls[1].PayloadJson)!.Action);
    }

    [Fact]
    public async Task C2缺少寻址条件时不调用门面()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        var service = CreateService(facade);

        var json = await service.ProposePauseJobJsonAsync(null, null, null, CreateScope(), CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
        await facade.DidNotReceive().PrecheckPauseAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task C3新建强制暂停态且未来触发时刻置空()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckAddJobAsync(Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], ["新增任务"], [Now.AddHours(3)]));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(90L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state, permissions: [MonitorJobPermissionCodes.Add]);
        var scope = CreateScope("session-3", state: state);

        var json = await service.ProposeAddCustomJobJsonAsync("""
                                                               {"jobId":123,"jobName":"夜间清理","executorName":"jobLogClean",
                                                                "triggerType":"cron","cronExpression":"0 0 3 * * ?","jobParams":"{\"a\":1}",
                                                                "paused":false}
                                                               """, scope, CancellationToken.None);

        // 服务端强制覆盖：忽略模型给出的 jobId/paused
        await facade.Received(1).PrecheckAddJobAsync(
            Arg.Is<CustomJobBo>(item => item.JobId == null && item.Paused), Arg.Any<CancellationToken>());

        using var document = JsonDocument.Parse(json);
        Assert.Equal(AiPendingActionKinds.SchedulingAddJob, document.RootElement.GetProperty("actionKind").GetString());
        Assert.Contains("暂停态", document.RootElement.GetProperty("note").GetString(), StringComparison.Ordinal);

        using var details = JsonDocument.Parse(document.RootElement.GetProperty("details").GetString()!);
        Assert.Empty(details.RootElement.GetProperty("preview").GetProperty("nextFireTimes").EnumerateArray());
        // Web 默认序列化忽略 null：JobId 被服务端置空后不应出现，而不是写成 null
        Assert.False(details.RootElement.GetProperty("body").TryGetProperty("jobId", out _));
        Assert.True(details.RootElement.GetProperty("body").GetProperty("paused").GetBoolean());

        var create = (AiToolActionCreate)store.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync))
            .GetArguments()[0]!;
        var payload = SchedulingActionPayload.DeserializeMutation(create.PayloadJson)!;
        Assert.Null(payload.JobId);
        Assert.True(payload.Body.Paused);
    }

    [Fact]
    public async Task C3非法JSON体返回invalid_arguments且不落库()
    {
        var store = Substitute.For<IAiToolActionStore>();
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>(), store);

        var json = await service.ProposeAddCustomJobJsonAsync("{ 坏 ", CreateScope(), CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task C4修改写入入参给出的jobId()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckUpdateJobAsync(Arg.Any<long>(), Arg.Any<CustomJobBo>(), Arg.Any<CancellationToken>())
            .Returns(new JobMutationPrecheckVo(true, [], ["Cron 表达式"], [Now.AddHours(3)]));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(91L);
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state, permissions: [MonitorJobPermissionCodes.Edit]);
        var scope = CreateScope("session-4", state: state);

        var json = await service.ProposeUpdateCustomJobJsonAsync(515, """
                                                                       {"jobId":999,"jobName":"夜间清理","executorName":"jobLogClean",
                                                                        "triggerType":"cron","cronExpression":"0 0 4 * * ?","paused":true}
                                                                       """, scope, CancellationToken.None);

        await facade.Received(1).PrecheckUpdateJobAsync(515,
            Arg.Is<CustomJobBo>(item => item.JobId == 515), Arg.Any<CancellationToken>());

        using var document = JsonDocument.Parse(json);
        Assert.Equal("515", document.RootElement.GetProperty("jobId").GetString());
        Assert.Equal(AiPendingActionKinds.SchedulingUpdateJob,
            document.RootElement.GetProperty("actionKind").GetString());

        var pending = state.TakePending();
        Assert.NotNull(pending);
        using var details = JsonDocument.Parse(pending!.DetailsJson!);
        Assert.Equal("515", details.RootElement.GetProperty("jobId").GetString());
        Assert.False(details.RootElement.GetProperty("body").TryGetProperty("jobId", out _));

        var create = (AiToolActionCreate)store.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == nameof(IAiToolActionStore.CreateAsync))
            .GetArguments()[0]!;
        Assert.Equal(515, SchedulingActionPayload.DeserializeMutation(create.PayloadJson)!.JobId);
        Assert.Contains("执行器不可修改", document.RootElement.GetProperty("note").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task C4非法jobId直接拒绝()
    {
        var service = CreateService(Substitute.For<ISchedulingAiToolFacade>());

        var json = await service.ProposeUpdateCustomJobJsonAsync(0, "{\"jobName\":\"x\"}",
            CreateScope(), CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("invalid_arguments", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task 本轮已有提案时拒绝再次生成()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(true, [], "任务甲", null));
        var store = Substitute.For<IAiToolActionStore>();
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));
        var service = CreateService(facade, store, state);

        var json = await service.ProposeTriggerJobJsonAsync("job-a", null, null, null, null,
            CreateScope("session-5", state: state), CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("proposal_limit_reached", document.RootElement.GetProperty("error").GetString());
        await store.DidNotReceive().CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 落库失败时归还轮级槽位()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.PrecheckTriggerAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new TriggerJobPrecheckVo(true, [], "任务甲", null));
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("数据库不可用"));
        var state = new AiToolProposalState();
        var service = CreateService(facade, store, state);

        var json = await service.ProposeTriggerJobJsonAsync("job-a", null, null, null, null,
            CreateScope("session-6", state: state), CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("scheduling_action_failed", document.RootElement.GetProperty("error").GetString());
        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public void 功能权限门与超管旁路按同一判定()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        var store = Substitute.For<IAiToolActionStore>();

        var denied = CreateService(facade, store, new AiToolProposalState(), permissions: []);
        Assert.False(denied.CanReadJob);
        Assert.False(denied.CanReadJobLog);
        Assert.False(denied.CanTrigger);
        Assert.False(denied.CanPause);
        Assert.False(denied.CanResume);
        Assert.False(denied.CanAddJob);
        Assert.False(denied.CanUpdateJob);

        var taskReader = CreateService(facade, store, new AiToolProposalState(),
            permissions: [MonitorJobPermissionCodes.List]);
        Assert.True(taskReader.CanReadJob);
        Assert.False(taskReader.CanReadJobLog);

        var logReader = CreateService(facade, store, new AiToolProposalState(),
            permissions: [MonitorJobPermissionCodes.JobLogList]);
        Assert.False(logReader.CanReadJob);
        Assert.True(logReader.CanReadJobLog);

        var superAdmin = CreateService(facade, store, new AiToolProposalState(), isSuperAdmin: true);
        Assert.True(superAdmin.CanReadJob);
        Assert.True(superAdmin.CanReadJobLog);
        Assert.True(superAdmin.CanTrigger);
        Assert.True(superAdmin.CanPause);
        Assert.True(superAdmin.CanResume);
        Assert.True(superAdmin.CanAddJob);
        Assert.True(superAdmin.CanUpdateJob);
    }

    [Fact]
    public async Task A7misfire页大小收敛()
    {
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetMisfireRecordsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<DateTime?>(),
                Arg.Any<DateTime?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var service = CreateService(facade);

        _ = await service.QueryMisfireRecordsJsonAsync(null, null, null, null, pageSize: 999,
            CancellationToken.None);

        await facade.Received(1).GetMisfireRecordsAsync(null, null, null, null, 20, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A6实例超量截断()
    {
        var instances = Enumerable.Range(0, 25)
            .Select(index => new JobInstanceVo($"instance-{index:D2}", "worker", Now, true, index == 0))
            .ToList();
        var facade = Substitute.For<ISchedulingAiToolFacade>();
        facade.GetJobInstancesAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(instances);
        var service = CreateService(facade);

        var json = await service.ListJobInstancesJsonAsync(null, CancellationToken.None);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(25, document.RootElement.GetProperty("total").GetInt32());
        Assert.True(document.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(20, document.RootElement.GetProperty("items").GetArrayLength());
    }

    private static SchedulingAiToolService CreateService(
        ISchedulingAiToolFacade facade,
        IAiToolActionStore? store = null,
        AiToolProposalState? state = null,
        IReadOnlyCollection<string>? permissions = null,
        bool isSuperAdmin = false)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = isSuperAdmin ? SystemConstants.SuperAdminUserId : 1,
            Username = "tester",
            Nickname = "测试用户",
            MenuPermission = new HashSet<string>(permissions ?? [])
        });

        return new SchedulingAiToolService(
            [facade],
            store is null ? [] : [store],
            currentUser,
            new FakeTimeProvider(Now),
            Options.Create(new AiOptions()));
    }

    private static AiTurnToolScope CreateScope(string sessionId = "session", long userId = 1,
        AiToolProposalState? state = null)
        => new()
        {
            UserId = userId,
            SessionId = sessionId,
            Proposals = state ?? new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        };

    private static JobInfoVo BuildJob(string name) => new(
        name,
        "mudadmin",
        name,
        "说明",
        3,
        5,
        true,
        "cron",
        "0 0 3 * * ?",
        null,
        null,
        false,
        true);

    private static JobOverviewVo BuildOverview() => new(
        24, 10, 8, 2, 80d, 120, 1, "online", 1, "Redis", true, [], []);
}
