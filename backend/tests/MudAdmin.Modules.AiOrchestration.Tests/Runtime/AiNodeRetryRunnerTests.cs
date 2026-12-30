using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>节点重试循环、检查点单次落账、取消语义与整场剩余墙钟硬约束用例。</summary>
public class AiNodeRetryRunnerTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 首次失败后重试成功应只写一次检查点且不重复累计节点数()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        var calls = 0;
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return calls == 1
                    ? Task.FromException<AiNodeModelResult>(new AiWorkflowExecutionException("NODE_FAILED", "抖动"))
                    : Task.FromResult(new AiNodeModelResult("恢复回答", null, 3, 2, "model-a", null, false));
            });
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":3,\"initialDelayMs\":0}}");
        var observer = new RecordingObserver();
        using var metrics = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);

        var result = await RunAsync(workflow, CreatePorts(model: model), observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("恢复回答", result.Canvas.FinalOutput?.Content);
        Assert.Equal(2, calls);
        Assert.Equal(3, result.Canvas.UsedNodes);
        Assert.Equal(1, observer.CountFinished("m"));
        Assert.Equal(1, observer.CountCheckpoint("m"));
        Assert.Empty(observer.Failed);
        var notice = Assert.Single(observer.Retries);
        Assert.Equal(1, notice.Attempt);
        Assert.Equal("NODE_FAILED", notice.ErrorCode);
        Assert.Equal("m", notice.NodeId);
        Assert.Contains(metrics.Of("ai.workflow.node_retry"), static m =>
            TestMetricRecorder.Tag(m, "nodeType") == AiNodeTypes.Llm
            && TestMetricRecorder.Tag(m, "outcome") == "triggered");
    }

    [Fact]
    public async Task 重试耗尽后应只记录一次失败节点且中间尝试不写检查点()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("持续故障"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":3,\"initialDelayMs\":0}}");
        var observer = new RecordingObserver();

        var result = await RunAsync(workflow, CreatePorts(model: model), observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.NodeFailed, result.ErrorCode);
        await model.Received(3).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Single(result.Canvas.FailedNodes);
        Assert.Equal("m", result.Canvas.FailedNodes[0].NodeId);
        Assert.Single(observer.Failed);
        Assert.Equal(0, observer.CountFinished("m"));
        Assert.Equal(0, observer.CountCheckpoint("m"));
        Assert.Equal(2, observer.Retries.Count);
        Assert.Collection(observer.Retries,
            static retry => Assert.Equal(1, retry.Attempt),
            static retry => Assert.Equal(2, retry.Attempt));
    }

    [Fact]
    public async Task 不在retryOn白名单内的错误码不应触发重试()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("不可重试"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":4,\"initialDelayMs\":0,\"retryOn\":[\"NODE_TIMEOUT\"]}}");
        var observer = new RecordingObserver();

        var result = await RunAsync(workflow, CreatePorts(model: model), observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        await model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Empty(observer.Retries);
        Assert.Single(observer.Failed);
    }

    [Fact]
    public async Task 默认重试码集合应覆盖节点超时()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        var calls = 0;
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return calls == 1
                    ? Task.FromException<AiNodeModelResult>(new AiWorkflowExecutionException("NODE_TIMEOUT", "超时"))
                    : Task.FromResult(new AiNodeModelResult("ok", null, 1, 1, "model-a", null, false));
            });
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":2,\"initialDelayMs\":0}}");

        var result = await RunAsync(workflow, CreatePorts(model: model));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task 未声明重试策略的节点失败仍只执行一次()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\"}");
        var observer = new RecordingObserver();

        var result = await RunAsync(workflow, CreatePorts(model: model), observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        await model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Empty(observer.Retries);
        Assert.Single(observer.Failed);
    }

    [Fact]
    public async Task 退避期间外部取消应立即终止且不重试()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("首次失败"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":4,\"initialDelayMs\":5000}}");
        using var cts = new CancellationTokenSource();
        var observer = new RecordingObserver(cts);

        var result = await RunAsync(workflow, CreatePorts(model: model), observer, ct: cts.Token);

        Assert.Equal(AiWorkflowRunStatuses.Cancelled, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, result.ErrorCode);
        await model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Single(observer.Retries);
        Assert.Empty(observer.Failed);
    }

    [Fact]
    public async Task 恢复重放入参存在时不走重试循环()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("重放失败"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":3,\"initialDelayMs\":0}}");
        var seed = new AiCanvasState { RunId = 7, RunKey = "run-key", UserId = 42 };
        seed.MarkCompleted("b");
        var resume = new AiWorkflowRunResume("m", JsonElement.Parse("\"载荷\""), seed);
        var observer = new RecordingObserver();
        var request = Request(budgetWallClockSeconds: 0);

        var result = await Runner(TimeProvider.System).ExecuteAsync(workflow, request,
            CreatePorts(model: model), resume: resume, observer: observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        await model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Empty(observer.Retries);
        Assert.Single(observer.Failed);
    }

    [Fact]
    public async Task 剩余墙钟预算在首批启动前耗尽应不启动任何节点并收敛NeedsAttention()
    {
        var stepClock = new SteppingClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromSeconds(5));
        var model = Substitute.For<IAiNodeModelInvoker>();
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\"}");
        var observer = new RecordingObserver();
        var runner = Runner(stepClock);

        var result = await runner.ExecuteAsync(workflow, Request(budgetWallClockSeconds: 1),
            CreatePorts(model: model), observer: observer);

        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.WallClockExceeded, result.ErrorCode);
        Assert.Empty(observer.Started);
        await model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
        Assert.Contains(observer.FaultedCodes, static code => code == AiOrchestrationRunCodes.WallClockExceeded);
    }

    [Fact]
    public async Task 在途节点因剩余墙钟耗尽超时应收敛墙钟预算错误而非节点超时()
    {
        var clock = new SettableTimeProvider(new DateTime(2026, 1, 1, 0, 0, 0));
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                clock.Now = clock.Now.AddSeconds(11);
                return Task.FromException<AiNodeModelResult>(new OperationCanceledException());
            });
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":3,\"initialDelayMs\":0}}");
        var observer = new RecordingObserver();
        var runner = new AiWorkflowRunner(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = 1, NodeTimeoutSeconds = 60 }),
            AiNodeHandlerSet.CreateDefault(), clock, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>());

        var result = await runner.ExecuteAsync(workflow, Request(budgetWallClockSeconds: 10),
            CreatePorts(model: model), observer: observer);

        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.WallClockExceeded, result.ErrorCode);
        Assert.Empty(result.Canvas.FailedNodes);
        Assert.Single(observer.Started, static nodeId => nodeId == "m");
        Assert.Empty(observer.Retries);
        Assert.Empty(observer.Failed);
        Assert.Contains(observer.FaultedCodes, static code => code == AiOrchestrationRunCodes.WallClockExceeded);
    }

    [Fact]
    public async Task 普通节点超时与整场墙钟预算应区分错误码()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\"}");

        var result = await RunAsync(workflow, CreatePorts(model: model));

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.NodeTimeout, result.ErrorCode);
        Assert.Single(result.Canvas.FailedNodes);
    }

    [Fact]
    public async Task 录制缺失异常应收敛为专属错误码且不进入节点重试()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AiReplayRecordMissingException("缺少录制"));
        var workflow = LlmGraph("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":3,\"initialDelayMs\":0}}");
        var observer = new RecordingObserver();

        var result = await RunAsync(workflow, CreatePorts(model: model), observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ReplayRecordMissing, result.ErrorCode);
        Assert.Equal(AiOrchestrationRunCodes.ReplayRecordMissing, result.Canvas.FailedNodes[0].Code);
        await model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        Assert.Empty(observer.Retries);
    }

    private static AiWorkflowRunner Runner(TimeProvider clock, int nodeTimeoutSeconds = 30)
        => new(Options.Create(new AiOrchestrationOptions
        {
            MaxConcurrentNodes = 1,
            NodeTimeoutSeconds = nodeTimeoutSeconds
        }), AiNodeHandlerSet.CreateDefault(), clock, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>());

    private static Task<AiWorkflowRunResult> RunAsync(AiCompiledWorkflow workflow, AiNodePorts ports,
        IAiRunObserver? observer = null, CancellationToken ct = default)
        => Runner(TimeProvider.System).ExecuteAsync(workflow, Request(), ports, observer: observer, ct: ct);

    private static AiWorkflowRunRequest Request(int budgetWallClockSeconds = 0)
        => new(7, "run-key", "chat", 1, 2, "session-1", 42, "tester", "hi", null, [],
            new AiAgentKnowledgeConfig(), 100, 0, budgetWallClockSeconds);

    private static AiCompiledWorkflow LlmGraph(string nodeParams)
        => _compiler.BuildExecutable(new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b"),
            new AiWorkflowNode("m", AiNodeTypes.Llm, "m", JsonElement.Parse(nodeParams)),
            new AiWorkflowNode("end", AiNodeTypes.Message, "end",
                JsonElement.Parse("{\"template\":\"{{m.content}}\",\"terminal\":true}"))
        ],
        [
            new AiWorkflowEdge("b", "m", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("m", "end", AiEdgeKinds.Sequential)
        ]));

    private static AiNodePorts CreatePorts(IAiNodeModelInvoker? model = null)
    {
        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 16));
        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));
        return new AiNodePorts(model ?? Substitute.For<IAiNodeModelInvoker>(),
            Substitute.For<IAiNodeAgentRunner>(), Substitute.For<IAiToolInvoker>(),
            Substitute.For<IKnowledgeRetriever>(), quota, mask);
    }

    private sealed class SteppingClock(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        private int _calls;

        public override DateTimeOffset GetUtcNow() => start + step * ++_calls;
    }

    private sealed class RecordingObserver(CancellationTokenSource? cancelOnRetry = null) : IAiRunObserver
    {
        public List<string> Started { get; } = [];
        public List<string> Finished { get; } = [];
        public List<string> Checkpoints { get; } = [];
        public List<(string NodeId, string Code)> Failed { get; } = [];
        public List<AiNodeRetryNotice> Retries { get; } = [];
        public List<string> FaultedCodes { get; } = [];

        public int CountFinished(string nodeId) => Finished.Count(id => id == nodeId);

        public int CountCheckpoint(string nodeId) => Checkpoints.Count(id => id == nodeId);

        public ValueTask NodeStartedAsync(AiCompiledNode node, CancellationToken ct = default)
        {
            Started.Add(node.NodeId);
            return ValueTask.CompletedTask;
        }

        public ValueTask NodeFinishedAsync(AiCompiledNode node, AiNodeExecutionData data, int cursor,
            CancellationToken ct = default)
        {
            Finished.Add(node.NodeId);
            return ValueTask.CompletedTask;
        }

        public ValueTask NodeFailedAsync(AiCompiledNode node, string code, string message, bool failFast,
            CancellationToken ct = default)
        {
            Failed.Add((node.NodeId, code));
            return ValueTask.CompletedTask;
        }

        public ValueTask NodeRetryAsync(AiNodeRetryNotice notice, CancellationToken ct = default)
        {
            Retries.Add(notice);
            cancelOnRetry?.Cancel();
            return ValueTask.CompletedTask;
        }

        public ValueTask BranchMatchedAsync(AiCompiledNode node, string? nextNodeId, string? condition,
            CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask VariablesAssignedAsync(AiCompiledNode node, IReadOnlyList<AiVariableAssignment> assignments,
            CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask<long> CheckpointWrittenAsync(AiRunCheckpoint checkpoint, CancellationToken ct = default)
        {
            Checkpoints.Add(checkpoint.NodeId);
            return ValueTask.FromResult(1L);
        }

        public ValueTask SuspendedAsync(AiNodeSuspend suspend, AiRunCheckpoint checkpoint,
            CancellationToken ct = default) => ValueTask.CompletedTask;

        public ValueTask FaultedAsync(string code, string message, CancellationToken ct = default)
        {
            FaultedCodes.Add(code);
            return ValueTask.CompletedTask;
        }
    }
}
