using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 编排指标用例：工具成功率、审批时延、重试率分母、检查点恢复结果、回放通过率的埋点与标签口径。
/// 采集走 Meter 真实订阅，验证的是「调用确实发生且标签闭合」，而不是内部计数变量。
/// </summary>
public class AiOrchestrationMetricsTests
{
    [Fact]
    public async Task 工具调用应按成败记录并携带工具名()
    {
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);
        var sink = new FakeSink();

        var success = Substitute.For<IAiToolInvoker>();
        success.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("命中 3 条"));
        var okPorts = AiEventRecordingPorts.Wrap(Ports(success), sink);
        await okPorts.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}"));

        var failed = Substitute.For<IAiToolInvoker>();
        failed.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("工具炸了"));
        var failPorts = AiEventRecordingPorts.Wrap(Ports(failed), sink);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => failPorts.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}")));

        var calls = recorder.Of("ai.orchestration.tool.call");
        Assert.Equal(2, calls.Count);
        Assert.Contains(calls, static call =>
            TestMetricRecorder.Tag(call, "result") == "success" && TestMetricRecorder.Tag(call, "tool") == "search_doc");
        Assert.Contains(calls, static call =>
            TestMetricRecorder.Tag(call, "result") == "failed" && TestMetricRecorder.Tag(call, "tool") == "search_doc");
    }

    [Fact]
    public void 审批时延负样本应计入丢弃而不上报直方图()
    {
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);

        AiOrchestrationMetrics.OnApprovalWait(-5, AiOrchestrationRunCodes.ApprovalAction);
        AiOrchestrationMetrics.OnApprovalWait(1_200, AiOrchestrationRunCodes.UserFillUpAction);

        var waits = recorder.Of("ai.orchestration.approval.wait");
        var wait = Assert.Single(waits);
        Assert.Equal(1_200d, wait.Value);
        Assert.Equal("user_fillup", TestMetricRecorder.Tag(wait, "action"));

        var dropped = Assert.Single(recorder.Of("ai.orchestration.approval.wait.dropped"));
        Assert.Equal(1L, dropped.Value);
    }

    [Fact]
    public async Task 回放对比应按一致性记录通过与否()
    {
        using var recorder = new TestMetricRecorder(AiOrchestrationMetrics.MeterName);
        var store = new FakeEventStore();
        store.Seed(1, Row(1, AiExecutionEventTypes.NodeFinished, "m",
            """{"nodeId":"m","content":"同一回答"}"""));
        store.Seed(2, Row(1, AiExecutionEventTypes.NodeFinished, "m",
            """{"nodeId":"m","content":"同一回答"}"""));
        store.Seed(3, Row(1, AiExecutionEventTypes.NodeFinished, "m",
            """{"nodeId":"m","content":"漂移回答"}"""));

        var replay = new AiReplayService(store, new AiReplayStateBuilder());

        var sameReport = await replay.DiffAsync(1, 2);
        Assert.Empty(sameReport.Differences);

        var changedReport = await replay.DiffAsync(1, 3);
        Assert.Single(changedReport.Differences);

        var diffs = recorder.Of("ai.orchestration.replay.diff");
        Assert.Equal(2, diffs.Count);
        Assert.Contains(diffs, static diff => TestMetricRecorder.Tag(diff, "result") == "same");
        Assert.Contains(diffs, static diff => TestMetricRecorder.Tag(diff, "result") == "changed");
    }

    private static AiNodeCallContext Call(string nodeId) =>
        new(7, "run-key", 1, 2, "session-1", nodeId, AiNodeTypes.Llm, "chat");

    private static AiNodePorts Ports(IAiToolInvoker tool)
        => new(Substitute.For<IAiNodeModelInvoker>(), Substitute.For<IAiNodeAgentRunner>(), tool,
            Substitute.For<IKnowledgeRetriever>(), Substitute.For<IAiNodeQuotaPort>(),
            Substitute.For<IAiNodeContentMaskPort>());

    private static AiExecutionEventRow Row(long seq, string eventType, string nodeId, string payloadJson)
        => new(0, seq, null, eventType, nodeId, payloadJson, DateTime.UnixEpoch);

    private sealed class FakeSink : IAiExecutionEventSink
    {
        public ValueTask ModelCalledAsync(AiModelCallEvent model, CancellationToken ct = default)
            => ValueTask.CompletedTask;

        public ValueTask ToolInvokedAsync(AiToolCallEvent tool, CancellationToken ct = default)
            => ValueTask.CompletedTask;

        public ValueTask ProposalConfirmedAsync(AiProposalConfirmedEvent proposal, CancellationToken ct = default)
            => ValueTask.CompletedTask;
    }

    private sealed class FakeEventStore : IExecutionEventStore
    {
        private readonly Dictionary<long, List<AiExecutionEventRow>> _byRun = new();

        public void Seed(long runId, params AiExecutionEventRow[] rows)
            => _byRun[runId] = rows.ToList();

        public Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_byRun.TryGetValue(runId, out var rows)
                ? rows.OrderBy(static row => row.Seq).ToList()
                : (IReadOnlyList<AiExecutionEventRow>)[]);

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>((IReadOnlyList<AiExecutionEventRow>)[]);
    }
}
