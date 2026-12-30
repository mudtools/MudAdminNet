using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
using MudAdmin.Modules.AiOrchestration.Tests;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// graph 分流入口行为测试：总闸/装配回落、编译失败转译、挂起快照两态、恢复校验与单飞 CAS、
/// 流式收口、非流式待办错误码，以及消费端断开不写终态。存储与端口全部以 NSubstitute 隔离。
/// </summary>
public class AiOrchestrationRunnerTests
{
    private const string AnswerFinalPhase = "answer_final";

    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 总闸关闭时非图智能体仍返回空交回既有引擎()
    {
        var harness = CreateHarness(enabled: false);
        harness.Contexts.PrepareAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiOrchestrationPreparedRun?>(null));

        Assert.Null(await harness.Runner.TryDispatchStreamAsync(Request()));
        Assert.Null(await harness.Runner.TryDispatchAsync(Request()));
    }

    [Fact]
    public async Task 总闸关闭时已发布编排图应显式提示不可用()
    {
        var harness = CreateHarness(enabled: false);
        var dsl = Dsl([Begin("b"), Message("m", """{"template":"x"}""")], [Seq("b", "m")]);
        // 先构建替身，避免在 Returns 参数里创建其他 NSubstitute 调用而丢失当前配置调用
        var prepared = Prepared(dsl);
        harness.Contexts.PrepareAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiOrchestrationPreparedRun?>(prepared));

        var streamError = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.TryDispatchStreamAsync(Request()));
        Assert.Equal(AiChatErrorCodes.AgentUnavailable, streamError.ErrorCode);
        Assert.Contains("Ai:Orchestration:Enabled=false", streamError.Message, StringComparison.Ordinal);

        var syncError = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.TryDispatchAsync(Request()));
        Assert.Equal(AiChatErrorCodes.AgentUnavailable, syncError.ErrorCode);
    }

    [Fact]
    public async Task 装配结果为空时应回落既有对话引擎()
    {
        var harness = CreateHarness();
        harness.Contexts.PrepareAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiOrchestrationPreparedRun?>(null));

        Assert.Null(await harness.Runner.TryDispatchStreamAsync(Request()));
        Assert.Null(await harness.Runner.TryDispatchAsync(Request()));
    }

    [Fact]
    public async Task 编译失败应转为智能体不可用错误()
    {
        var harness = CreateHarness();
        var dsl = Dsl([Begin("b")], [Seq("b", "missing")]);

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.TryDispatchStreamAsync(Request(), Prepared(dsl)));

        Assert.Equal(AiChatErrorCodes.AgentUnavailable, exception.ErrorCode);
    }

    [Fact]
    public async Task 运行不存在时恢复应拒绝()
    {
        var harness = CreateHarness();

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.ResumeAsync(5, new AiOrchestrationResumeRequest("k", Payload("{}"))));

        Assert.Equal(AiChatErrorCodes.WorkflowRunNotFound, exception.ErrorCode);
    }

    [Fact]
    public async Task 幂等键不一致时应拒绝续跑()
    {
        var harness = CreateHarness();

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.ResumeAsync(7, new AiOrchestrationResumeRequest("wrong", Payload("{}"))));

        Assert.Equal(AiChatErrorCodes.WorkflowResumeRejected, exception.ErrorCode);
    }

    [Fact]
    public async Task 缺少检查点时应拒绝续跑()
    {
        var harness = CreateHarness();

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.ResumeAsync(7, new AiOrchestrationResumeRequest("7", Payload("{}"))));

        Assert.Equal(AiChatErrorCodes.WorkflowResumeRejected, exception.ErrorCode);
    }

    [Fact]
    public async Task 三元组漂移时应拒绝续跑()
    {
        var harness = CreateHarness();
        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        var prepared = Prepared(dsl);
        BindRun(harness, compiled);
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(prepared);
        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled, "deadbeef"));

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.ResumeAsync(7, new AiOrchestrationResumeRequest("7", Payload("{}"))));

        Assert.Equal(AiChatErrorCodes.WorkflowResumeRejected, exception.ErrorCode);
    }

    [Fact]
    public async Task CAS未获得执行权时应返回未推进且不写终态()
    {
        var harness = CreateHarness();
        harness.Current.Status = AiWorkflowRunStatuses.WaitingForUser;
        harness.ResumeAvailable = false;
        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        var prepared = Prepared(dsl);
        BindRun(harness, compiled);
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(prepared);
        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled));

        var result = await harness.Runner.ResumeAsync(
            7, new AiOrchestrationResumeRequest("7", Payload("{\"email\":\"a@b.com\"}")));

        Assert.False(result.Advanced);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, result.Status);
        await harness.Runs.DidNotReceive().CompleteAsync(7, Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await harness.Checkpoints.DidNotReceive().AppendAsync(
            Arg.Any<SysAiWorkflowCheckpoint>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 挂起快照仅在等待且携带待办时下发()
    {
        var harness = CreateHarness();
        harness.Current.Status = AiWorkflowRunStatuses.Running;
        Assert.Null(await harness.Runner.GetPendingSnapshotAsync(7));

        harness.Current.Status = AiWorkflowRunStatuses.WaitingForUser;
        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(StateJson: "{}"));
        Assert.Null(await harness.Runner.GetPendingSnapshotAsync(7));

        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(StateJson: SuspendedCanvasJson()));
        var snapshot = await harness.Runner.GetPendingSnapshotAsync(7);

        Assert.NotNull(snapshot);
        Assert.Equal(7, snapshot!.RunId);
        Assert.Equal("f", snapshot.NodeId);
        Assert.Equal(AiOrchestrationRunCodes.UserFillUpAction, snapshot.ActionKind);
        Assert.NotNull(snapshot.PendingAction);
        Assert.Contains("email", snapshot.RequiredFields);
    }

    [Fact]
    public async Task 填表挂起后提交应续跑至成功()
    {
        var harness = CreateHarness();
        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        var ports = CreatePorts();
        var prepared = Prepared(dsl, ports);
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(prepared);

        var dispatch = await harness.Runner.TryDispatchStreamAsync(Request(), Prepared(dsl, ports));
        Assert.NotNull(dispatch);

        var phases = new List<string?>();
        await foreach (var chunk in dispatch!.Stream)
        {
            phases.Add(chunk.Phase);
        }

        Assert.Contains(AiChatStreamPhases.WaitingUser, phases);
        Assert.DoesNotContain(AnswerFinalPhase, phases);
        await harness.Runs.Received().SuspendAsync(7, "f", Arg.Any<long>(), Arg.Any<int>(),
            Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled, StateJson: SuspendedCanvasJson()));
        var snapshot = await harness.Runner.GetPendingSnapshotAsync(7);
        Assert.NotNull(snapshot);
        Assert.Equal("f", snapshot!.NodeId);

        var resumed = await harness.Runner.ResumeAsync(
            7, new AiOrchestrationResumeRequest("7", Payload("{\"email\":\"a@b.com\"}")));

        Assert.True(resumed.Advanced);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, resumed.Status);
        await harness.Runs.Received().CompleteAsync(7, AiWorkflowRunStatuses.Succeeded,
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 恢复成功应记录运行发起检查点恢复与审批时延()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var clock = new SettableTimeProvider(start);
        var harness = CreateHarness(timeProvider: clock);
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);

        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        var ports = CreatePorts();
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(Prepared(dsl, ports));

        var dispatch = await harness.Runner.TryDispatchStreamAsync(Request(), Prepared(dsl, ports));
        Assert.NotNull(dispatch);
        await foreach (var _ in dispatch!.Stream)
        {
        }

        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled, StateJson: SuspendedCanvasJson(), createTime: start));
        clock.Now = start.AddMinutes(3);

        var resumed = await harness.Runner.ResumeAsync(
            7, new AiOrchestrationResumeRequest("7", Payload("{\"email\":\"a@b.com\"}")));
        Assert.True(resumed.Advanced);

        var started = Assert.Single(recorder.Of("ai.orchestration.run.started"));
        Assert.Equal(1L, started.Value);

        var recovered = Assert.Single(recorder.Of("ai.orchestration.checkpoint.recover"));
        Assert.Equal("restored", TestMetricRecorder.Tag(recovered, "result"));

        var wait = Assert.Single(recorder.Of("ai.orchestration.approval.wait"));
        Assert.Equal(180_000d, wait.Value);
        Assert.Equal("user_fillup", TestMetricRecorder.Tag(wait, "action"));
    }

    [Fact]
    public async Task CAS未获得执行权应记录冲突结果()
    {
        var harness = CreateHarness();
        harness.Current.Status = AiWorkflowRunStatuses.WaitingForUser;
        harness.ResumeAvailable = false;
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);

        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        BindRun(harness, compiled);
        var ports = CreatePorts();
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(Prepared(dsl, ports));
        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled, StateJson: SuspendedCanvasJson()));

        var result = await harness.Runner.ResumeAsync(
            7, new AiOrchestrationResumeRequest("7", Payload("{}")));

        Assert.False(result.Advanced);
        var conflict = Assert.Single(recorder.Of("ai.orchestration.checkpoint.recover"));
        Assert.Equal("conflict", TestMetricRecorder.Tag(conflict, "result"));
    }

    [Fact]
    public async Task 三元组漂移应记录拒绝结果()
    {
        var harness = CreateHarness();
        var dsl = FillUpGraph();
        var compiled = _compiler.BuildExecutable(dsl);
        BindRun(harness, compiled);
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);

        var ports = CreatePorts();
        harness.Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(Prepared(dsl, ports));
        harness.Checkpoints.GetLatestAsync(7, Arg.Any<CancellationToken>())
            .Returns(NewCheckpoint(compiled, "deadbeef"));

        await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.ResumeAsync(7, new AiOrchestrationResumeRequest("7", Payload("{}"))));

        var rejected = Assert.Single(recorder.Of("ai.orchestration.checkpoint.recover"));
        Assert.Equal("rejected", TestMetricRecorder.Tag(rejected, "result"));
    }

    [Fact]
    public async Task 流式接管成功应下发终答并收口终态()
    {
        var harness = CreateHarness();
        var dsl = Dsl([Begin("b"), Message("m", "你好", terminal: true)], [Seq("b", "m")]);

        var dispatch = await harness.Runner.TryDispatchStreamAsync(Request(), Prepared(dsl));
        Assert.NotNull(dispatch);

        var frames = new List<AiChatStreamChunk>();
        await foreach (var chunk in dispatch!.Stream)
        {
            frames.Add(chunk);
        }

        Assert.Contains(frames, static frame => frame.Phase == AnswerFinalPhase && frame.Delta == "你好");
        Assert.True(frames[^1].Done);
        await harness.Runs.Received().CompleteAsync(7, AiWorkflowRunStatuses.Succeeded,
            Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非流式接管遇挂起应以待办错误码表达()
    {
        var harness = CreateHarness();
        var dsl = FillUpGraph();

        var exception = await Assert.ThrowsAsync<AiChatException>(
            () => harness.Runner.TryDispatchAsync(Request(), Prepared(dsl)));

        Assert.Equal(AiChatErrorCodes.WaitingUser, exception.ErrorCode);
        await harness.Runs.Received().SuspendAsync(7, "f", Arg.Any<long>(), Arg.Any<int>(),
            Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 消费端提前断开应取消生产端且不写终态()
    {
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Substitute.For<IAiNodeModelInvoker>();
        // Llm→terminal Message 形态启用延迟流式：端口调用走 OpenStreamAsync，取消沿迭代器上抛。
        model.OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => PendingStream(call.Arg<CancellationToken>()));

        var ports = CreatePorts() with { Model = model };
        var dsl = Dsl([Begin("b"), Llm("l"), Message("m", "ok", terminal: true)],
            [Seq("b", "l"), Seq("l", "m")]);
        var harness = CreateHarness();

        var dispatch = await harness.Runner.TryDispatchStreamAsync(Request(), Prepared(dsl, ports));
        Assert.NotNull(dispatch);

        await foreach (var _ in dispatch!.Stream)
        {
            break;
        }

        await harness.Runs.DidNotReceive().CompleteAsync(7, Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        Assert.NotEqual(AiWorkflowRunStatuses.Succeeded, harness.Current.Status);
    }

    /// <summary>被永久阻塞的流式端口：仅在取消时沿迭代器抛出，用于验证断开不落终态。</summary>
    private static async IAsyncEnumerable<AiNodeStreamFrame> PendingStream([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        yield return new AiNodeStreamFrame("回答");
    }

    private static RunnerHarness CreateHarness(bool enabled = true, TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var harness = new RunnerHarness
        {
            Current = new SysAiWorkflowRun
            {
                Id = 7,
                RunKey = "7",
                Source = AiWorkflowRunSources.Chat,
                SessionId = "session-1",
                AgentId = 42,
                AgentVersionId = 2,
                OrchestrationMode = AiOrchestrationModes.Graph,
                Status = AiWorkflowRunStatuses.Pending,
                BudgetNodes = 100,
                BudgetTokens = 0,
            },
        };

        var runs = Substitute.For<IAiWorkflowRunStore>();
        runs.GetAsync(7, Arg.Any<CancellationToken>()).Returns(_ => harness.Current);
        runs.CreateAsync(Arg.Any<SysAiWorkflowRun>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                harness.Current = call.Arg<SysAiWorkflowRun>();
                return harness.Current;
            });
        runs.TryStartAsync(7, Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                harness.Current.Status = AiWorkflowRunStatuses.Running;
                return true;
            });
        runs.TryResumeAsync(7, Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (!harness.ResumeAvailable)
                {
                    return false;
                }

                harness.Current.Status = AiWorkflowRunStatuses.Running;
                return true;
            });
        runs.RenewLeaseAsync(7, Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.CompletedTask);
        runs.SuspendAsync(7, Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                harness.Current.Status = AiWorkflowRunStatuses.WaitingForUser;
                harness.Current.CheckpointId = call.ArgAt<long>(2);
                harness.Current.CurrentNodeId = call.ArgAt<string>(1)!;
                return true;
            });
        runs.CompleteAsync(7, Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                harness.Current.Status = call.ArgAt<string>(1);
                return true;
            });

        var checkpoints = Substitute.For<IAiWorkflowCheckpointStore>();
        checkpoints.AppendAsync(Arg.Any<SysAiWorkflowCheckpoint>(), Arg.Any<CancellationToken>())
            .Returns(9L);

        var events = Substitute.For<IExecutionEventStore>();
        events.AppendAsync(Arg.Any<AiExecutionEventWrite>(), Arg.Any<CancellationToken>()).Returns(1L);

        var ids = Substitute.For<IIdGenerator>();
        ids.NextId().Returns(7L);

        var contexts = Substitute.For<IAiOrchestrationRunContextProvider>();

        var options = new AiOrchestrationOptions
        {
            Enabled = enabled,
            MaxNodesPerRun = 100,
            MaxConcurrentNodes = 1,
            LeaseSeconds = 30,
        };
        var inner = new AiWorkflowRunner(Options.Create(options), AiNodeHandlerSet.CreateDefault(),
            clock, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<IAiWorkflowRunStore>());
        var autoRegression = new AiEvalAutoRegressionService(
            Substitute.For<IAiEvalSetStore>(), Substitute.For<IAiEvalCaseStore>(), events, checkpoints,
            Options.Create(new AiEvalAutoRegressionOptions()), clock,
            NullLogger<AiEvalAutoRegressionService>.Instance);
        var lifecycle = new AiWorkflowRunLifecycle(runs, ids, clock, Options.Create(options),
            new AiWorkflowRunRecorderFactory(checkpoints, runs, events, clock, NullLoggerFactory.Instance,
                Options.Create(options)),
            autoRegression, NullLogger<AiWorkflowRunLifecycle>.Instance);
        harness.Runner = new AiOrchestrationRunner(Options.Create(options), _compiler, inner, runs,
            checkpoints, clock, contexts, NullLogger<AiOrchestrationRunner>.Instance,
            Options.Create(new AiReplayOptions()), lifecycle);
        harness.Runs = runs;
        harness.Checkpoints = checkpoints;
        harness.Events = events;
        harness.Contexts = contexts;
        return harness;
    }

    private static void BindRun(RunnerHarness harness, AiCompiledWorkflow compiled)
    {
        harness.Current.WorkflowDslHash = compiled.SemanticHash;
        harness.Current.WorkflowSchemaVersion = compiled.Dsl.SchemaVersion;
        harness.Current.CompilerVersion = AiWorkflowDslCodec.CompilerVersion;
    }

    private static AiWorkflowDsl FillUpGraph()
        => Dsl(
            [Begin("b"), UserFillUp("f", "补充信息", "email"), Message("m", "ok", terminal: true)],
            [Seq("b", "f"), Seq("f", "m")]);

    private static SysAiWorkflowCheckpoint NewCheckpoint(AiCompiledWorkflow? compiled = null,
        string? hashOverride = null, string? StateJson = null, DateTime? createTime = null)
        => new()
        {
            Id = 9,
            RunId = 7,
            NodeId = "f",
            Cursor = 1,
            CreateTime = createTime,
            StateJson = StateJson ?? SuspendedCanvasJson(),
            DslHash = hashOverride ?? compiled?.SemanticHash ?? _compiler.BuildExecutable(FillUpGraph()).SemanticHash,
            WorkflowSchemaVersion = compiled?.Dsl.SchemaVersion ?? AiWorkflowDsl.SupportedSchemaVersion,
            CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
        };

    private static string SuspendedCanvasJson()
    {
        var canvas = new AiCanvasState
        {
            RunId = 7,
            RunKey = "7",
            Source = AiWorkflowRunSources.Chat,
            AgentId = 42,
            AgentVersionId = 2,
            SessionId = "session-1",
            Query = "hi",
            UserId = 7,
            UserName = "tester",
        };
        canvas.MarkCompleted("b");
        canvas.PendingSuspend = new AiNodeSuspend(7, "7", "f", AiNodeTypes.UserFillUp,
            AiOrchestrationRunCodes.UserFillUpAction, null, null, ["email"], "补充信息");
        return canvas.ToJson();
    }

    private static AiOrchestrationPreparedRun Prepared(AiWorkflowDsl dsl, AiNodePorts? ports = null)
        => new(42, 2, "session-1", dsl, "model-a", [], null, new AiAgentKnowledgeConfig(),
            ports ?? CreatePorts(), "hi", 7, "tester", AiWorkflowRunSources.Chat);

    private static AiNodePorts CreatePorts()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("模型回答", "推理", 10, 5, "model-a", null, false));

        var agent = Substitute.For<IAiNodeAgentRunner>();
        agent.RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeAgentResult("智能体回答", null, 10, 5, 1, "model-a", null, null, false));

        var tool = Substitute.For<IAiToolInvoker>();
        tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("{}"));

        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], []));

        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 16));
        quota.SnapshotAsync(Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaSnapshot(0, 0, 0));

        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));
        mask.StartAsync(Arg.Any<CancellationToken>())
            .Returns(Substitute.For<IAiNodeStreamingMask>());

        return new AiNodePorts(model, agent, tool, retrieval, quota, mask);
    }

    private static AiChatRequest Request() => new("session-1", []);

    private static JsonElement Payload(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static JsonElement Params(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowDsl Dsl(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges);

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Message(string id, string template, bool terminal = false)
        => new(id, AiNodeTypes.Message, $"{id}-消息",
            Params($"{{\"template\":{JsonSerializer.Serialize(template)},\"terminal\":{(terminal ? "true" : "false")}}}"));

    private static AiWorkflowNode Llm(string id)
        => new(id, AiNodeTypes.Llm, $"{id}-大模型", Params("""{"modelKey":"k","systemInstruction":"s"}"""));

    private static AiWorkflowNode UserFillUp(string id, string title, params string[] required)
        => new(id, AiNodeTypes.UserFillUp, $"{id}-填表",
            Params($"{{\"formTitle\":{JsonSerializer.Serialize(title)},\"requiredFields\":{JsonSerializer.Serialize(required)}}}"));

    private static AiWorkflowEdge Seq(string from, string to)
        => new(from, to, AiEdgeKinds.Sequential);

    private sealed class RunnerHarness
    {
        public AiOrchestrationRunner Runner = null!;
        public IAiWorkflowRunStore Runs = null!;
        public IAiWorkflowCheckpointStore Checkpoints = null!;
        public IExecutionEventStore Events = null!;
        public IAiOrchestrationRunContextProvider Contexts = null!;
        public SysAiWorkflowRun Current = null!;
        public bool ResumeAvailable { get; set; } = true;
    }
}
