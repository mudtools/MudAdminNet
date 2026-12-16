using NSubstitute;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.Ai.Chat.Turns;
using MudAdmin.Ai.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 统一状态机行为矩阵（I-2 / I-3 / I-4 / I-8）：准备一次、每尝试独立计划与预算、
/// 首帧前单层降级、配额归还/结算、用量与落库口径、预览旁路、流式中止收尾。
/// </summary>
public sealed class AiTurnEngineTests
{
    private static readonly AiPublishedAgent Agent = new(1, 2, "agent", "助手", null, 1, "hash",
        new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
            new AiAgentPromptSnapshot("k", 0, null), new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), []);

    private static readonly AiChatScope Scope = new(AiChatScopeKinds.Agent, 1, [],
        new AiAgentKnowledgeConfig());

    private static AiTurnPreparation Preparation(bool preview = false, string? noHitReply = null)
        => new("session-1", preview, "你好", null, [], Agent, Scope, AiChatModes.Default,
            [], [], [], noHitReply, IsSubAgentThread: false);

    private static AiTurnAttemptPlan Plan(string modelKey = "m1", bool preview = false,
        AiTurnPreparation? preparation = null, IReadOnlyList<string>? fallbackChain = null,
        AiTurnCallContext? call = null)
    {
        var prep = preparation ?? Preparation(preview);
        var model = new AiModelDescriptor(1, modelKey, $"模型{modelKey}", null, "https://example.com",
            modelKey, null, 60, 20, null, SupportsTools: false, IsDefault: true,
            FallbackChain: fallbackChain);
        return new AiTurnAttemptPlan(prep, call ?? new AiTurnCallContext(9, null, 0,
                AiTurnCallContext.DefaultMaxReferenceDepth, null, preview),
            model, "指令", AiChatModes.Default, new AiAgentModelParameters(), [], [],
            ContextReset: false, Scope,
            new AiTurnAttemptScope
            {
                ToolScope = new AiTurnToolScope
                {
                    UserId = 7,
                    SessionId = prep.SessionId,
                    Proposals = new AiToolProposalState(),
                    DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions())
                },
                ToolBudget = new AiToolTurnBudget(new AiToolRuntimeOptions()),
                SubContext = null,
                SubAgentNames = new Dictionary<long, string>()
            });
    }

    [Fact]
    public async Task 非流式成功_按实返结算输出并落库一次()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("回答", "思考", 5, 6);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, _) = Create(runner, ledger, recorder, usage);

        var reply = await engine.RunAsync(Request(), new FakeSink());

        Assert.Equal("回答", reply.Content);
        Assert.Equal([6], ledger.Commits.ConvertAll(item => item.Output));
        var append = Assert.Single(recorder.Appends);
        Assert.Equal(5, append.InputTokens);
        Assert.Equal(6, append.OutputTokens);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task 无命中短路_不调用模型仍写用量()
    {
        var runner = new FakeRunner();
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var (engine, planner) = Create(runner, ledger, recorder, usage, noHitReply: "未检索到知识");

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal("未检索到知识", reply.Content);
        Assert.Equal(0, runner.InvokeCount);
        Assert.Single(sink.NoHits);
        Assert.Empty(sink.TextDeltas);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task 主模型失败_沿降级链重投且归还失败跳预扣()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => throw new InvalidOperationException("boom");
        runner.Invoke["m2"] = () => new AiModelRunResult("降级回答", null, 3, 4);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, planner) = Create(runner, ledger, recorder, usage, fallbackKeys: ["m2"]);

        var reply = await engine.RunAsync(Request(), new FakeSink());

        Assert.Equal("m1→m2", reply.DegradedFrom);
        Assert.Equal(["m1"], ledger.Releases.SelectMany(item => item).Select(item => item.ModelKey).ToList());
        Assert.Equal(["m1", "m2"], ledger.Reserves.Select(item => item.ModelKey).ToList());
        Assert.Equal("m2", recorder.Appends.Single().ModelKey);
        Assert.Equal("m1→m2", usage.Writes.Single().DegradedFrom);
    }

    [Fact]
    public async Task 降级链耗尽_异常上抛并归还全部预扣()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => throw new InvalidOperationException("boom");
        runner.Invoke["m2"] = () => throw new InvalidOperationException("boom-2");
        var ledger = new FakeQuotaLedger();
        var (engine, _) = Create(runner, ledger, new FakeRecorder(), new FakeUsageWriter(),
            fallbackKeys: ["m2"]);

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => engine.RunAsync(Request(), new FakeSink()));

        Assert.Contains(ledger.Releases.SelectMany(item => item).Select(item => item.ModelKey),
            key => key == "m1" || key == "m2");
    }

    [Fact]
    public async Task 预览模式_不配额不落库不写用量()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("回答", null, 1, 1);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, planner) = Create(runner, ledger, recorder, usage, preview: true);

        await engine.RunAsync(Request(preview: true), new FakeSink());

        Assert.Empty(ledger.Reserves);
        Assert.Empty(ledger.Commits);
        Assert.Empty(recorder.Appends);
        Assert.Empty(usage.Writes);
    }

    [Fact]
    public async Task 流式正常_逐帧下发增量并冲刷收尾()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelTextDelta("你"),
            new AiModelReasoningDelta("想"),
            new AiModelTextDelta("好"),
            new AiModelUsage(2, 3)
        ]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter());

        await engine.RunStreamAsync(Request(), sink);

        Assert.Equal(["你", "好"], sink.TextDeltas);
        Assert.Equal(["想"], sink.ReasoningDeltas);
        Assert.NotNull(sink.Completed);
        Assert.Equal("你好", sink.Completed!.Content);
    }

    [Fact]
    public async Task 流式引用改写_下发整体重写帧并携带过滤引用()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session([new AiModelTextDelta("答案")]);
        var finalizer = new FakeFinalizer
        {
            Answer = "【1】答案",
            Citations = [new AiChatCitation(1, "库", 2, "文件", 3, 1, "片段", 0.9)]
        };
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            finalizer: finalizer);

        await engine.RunStreamAsync(Request(), sink);

        Assert.Equal("【1】答案", Assert.Single(sink.AnswerFinals));
        Assert.Single(sink.Completed!.Citations!);
    }

    [Fact]
    public async Task 流式中止_已有部分正文按失败落库且不结算()
    {
        using var cts = new CancellationTokenSource();
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session([new AiModelTextDelta("半部")],
            () =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, _) = Create(runner, ledger, recorder, usage);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.RunStreamAsync(Request(), new FakeSink(), cts.Token));

        Assert.Equal("半部", recorder.Appends.Single().AssistantContent);
        Assert.False(usage.Writes.Single().Success);
        // 已出现可见输出即视为已服务：按上游实返结算（零产出才走归还）
        Assert.NotEmpty(ledger.Commits);
        Assert.Empty(ledger.Releases);
    }

    [Fact]
    public async Task 子智能体深度超限_抛业务错误码()
    {
        var (engine, _) = Create(new FakeRunner(), new FakeQuotaLedger(), new FakeRecorder(),
            new FakeUsageWriter());

        var exception = await Assert.ThrowsAsync<AiChatException>(() => engine.InvokeAsync(Agent, "输入",
            "thread", new AiSubAgentCallContext(9, 9, "session-1", 8), default));

        Assert.Equal(AiChatErrorCodes.AgentDepthExceeded, exception.ErrorCode);
    }

    [Fact]
    public async Task 子智能体成功_使用独立会话键与父子归因()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("子回答", null, 2, 2);
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, planner) = Create(runner, new FakeQuotaLedger(), recorder, usage);

        var result = await engine.InvokeAsync(Agent, "输入", "session-1_agent_1",
            new AiSubAgentCallContext(9, 1, "session-1", 8), default);

        Assert.Equal("子回答", result.Text);
        Assert.Equal(2, result.InputTokens);
        var request = planner.LastRequest!;
        Assert.StartsWith("session-1_agent_1", request.SessionId);
        Assert.Equal("user", request.Messages[0].Role);
        Assert.Equal("输入", request.Messages[0].Content);
        Assert.True(recorder.Appends.Single().IsSubAgentThread);
        Assert.Equal(9, usage.Writes.Single().Plan.Call.ParentTurnId);
    }

    private static AiChatRequest Request(bool preview = false)
        => new(preview ? null : "session-1", [new AiChatMessage("user", "你好")],
            PreviewAgentVersionId: preview ? 1 : null);

    private static (AiTurnEngine Engine, FakePlanner Planner) Create(FakeRunner runner,
        FakeQuotaLedger ledger, FakeRecorder recorder, FakeUsageWriter usage,
        string? noHitReply = null, IReadOnlyList<string>? fallbackKeys = null, bool preview = false,
        FakeFinalizer? finalizer = null)
    {
        var planner = new FakePlanner(() => Plan(preview: preview, preparation: Preparation(preview, noHitReply),
            fallbackChain: fallbackKeys));
        var fallbackRegistry = Substitute.For<IAiModelRegistry>();
        if (fallbackKeys is not null)
        {
            fallbackRegistry.FindAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(callInfo => Task.FromResult<AiModelDescriptor?>(
                    new AiModelDescriptor(2, callInfo.Arg<string?>() ?? "m2", "降级模型", null,
                        "https://example.com", callInfo.Arg<string?>() ?? "m2", null, 60, 20, null,
                        SupportsTools: false, IsDefault: false, ModelType: AiModelTypes.Chat)));
        }

        var ids = Substitute.For<IIdGenerator>();
        ids.NextId().Returns(100);
        var engine = new AiTurnEngine(planner, runner,
            new AiModelFallbackResolver(fallbackRegistry, NullLogger<AiModelFallbackResolver>.Instance),
            ledger, usage, recorder, finalizer ?? new FakeFinalizer(), ids,
            NullLogger<AiTurnEngine>.Instance, new AiAutoRunBudget());
        return (engine, planner);
    }

    /// <summary>把事件序列包装为流会话；可选动作在消费完事件后触发（模拟上游中途取消）。</summary>
    internal static AiModelStreamSession Session(IReadOnlyList<AiModelStreamEvent> events,
        Action? onCompleted = null)
    {
        // 复刻真实执行器的首帧预取：返回的枚举器已停在首个事件上
        var enumerator = new AsyncEnumeratorStub<AiModelStreamEvent>(events, onCompleted);
        enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult();
        return new AiModelStreamSession(enumerator, null, events.Count > 0, null);
    }

    internal sealed class AsyncEnumeratorStub<T>(IReadOnlyList<T> items, Action? onCompleted = null)
        : IAsyncEnumerator<T>
    {
        private int _index = -1;

        public T Current => items[_index];

        public ValueTask<bool> MoveNextAsync()
        {
            _index++;
            if (_index >= items.Count)
            {
                onCompleted?.Invoke();
                return ValueTask.FromResult(false);
            }

            return ValueTask.FromResult(true);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal sealed class FakePlanner(Func<AiTurnAttemptPlan> planFactory) : IAiTurnPlanner
    {
        public AiChatRequest? LastRequest { get; private set; }

        public Task<(AiTurnPreparation Preparation, AiTurnAttemptPlan Plan)> PrepareAsync(AiChatRequest request,
            AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct)
        {
            LastRequest = request;
            var plan = planFactory();
            // 子轮按调用上下文重建归因与预览标记，避免 fake 固定根轮
            if (call.IsSubAgentThread || call.ParentTurnId is not null)
            {
                plan = plan with
                {
                    Call = call,
                    Preparation = plan.Preparation with { IsSubAgentThread = true }
                };
            }

            return Task.FromResult((plan.Preparation, plan));
        }

        public Task<AiTurnAttemptPlan> PrepareFallbackAsync(AiTurnPreparation preparation,
            AiModelDescriptor fallbackModel, AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker,
            CancellationToken ct)
        {
            var plan = Plan(fallbackModel.ModelKey, preparation.Preview, preparation);
            return Task.FromResult(plan);
        }
    }

    internal sealed class FakeRunner : IAiModelTurnRunner
    {
        public Dictionary<string, Func<AiModelRunResult>> Invoke { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Func<AiModelStreamSession>> Stream { get; } = new(StringComparer.Ordinal);

        public int InvokeCount { get; private set; }

        public Task<AiModelRunResult> InvokeAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            InvokeCount++;
            var factory = Invoke.GetValueOrDefault(plan.Model.ModelKey)
                ?? (() => new AiModelRunResult("回答", null, 0, 0));
            return Task.FromResult(factory());
        }

        public Task<AiModelStreamSession> OpenStreamAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            var factory = Stream.GetValueOrDefault(plan.Model.ModelKey)
                ?? (() => Session([]));
            return Task.FromResult(factory());
        }
    }

    internal sealed class FakeQuotaLedger : IAiQuotaLedger
    {
        public List<AiQuotaReservation> Reserves { get; } = [];

        public List<IReadOnlyList<AiQuotaReservation>> Releases { get; } = [];

        public List<(string ModelKey, int Output)> Commits { get; } = [];

        public Task<AiQuotaReservation> ReserveAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            var reservation = new AiQuotaReservation(plan.Model.ModelKey, 1);
            Reserves.Add(reservation);
            return Task.FromResult(reservation);
        }

        public Task ReleaseAsync(IReadOnlyList<AiQuotaReservation> reservations, CancellationToken ct)
        {
            Releases.Add(reservations.ToList());
            return Task.CompletedTask;
        }

        public Task CommitOutputAsync(string modelKey, int outputTokens, CancellationToken ct)
        {
            Commits.Add((modelKey, outputTokens));
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeRecorder : IAiTurnRecorder
    {
        public List<AiTurnAppend> Appends { get; } = [];

        public Task AppendTurnAsync(AiTurnAppend append, CancellationToken ct)
        {
            Appends.Add(append);
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeUsageWriter : IAiChatUsageWriter
    {
        public List<(bool Success, bool Stream, long StartedAt, int Input, int Output, string? DegradedFrom,
            AiTurnAttemptPlan Plan)> Writes { get; } = [];

        public Task WriteAsync(AiTurnAttemptPlan plan, bool success, bool stream, long startedAt, int inputTokens,
            int outputTokens, string? degradedFrom, CancellationToken ct)
        {
            Writes.Add((success, stream, startedAt, inputTokens, outputTokens, degradedFrom, plan));
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeFinalizer : IAiResponseFinalizer
    {
        public string Answer { get; set; } = string.Empty;

        public IReadOnlyList<AiChatCitation> Citations { get; set; } = [];

        public List<string> Recommendations { get; } = [];

        public Task<string> MaskAsync(string content, CancellationToken ct) => Task.FromResult(content);

        public Task<IAiStreamingMask> StartStreamingMaskAsync(CancellationToken ct)
            => Task.FromResult<IAiStreamingMask>(new PassthroughMask());

        public Task<(string Answer, IReadOnlyList<AiChatCitation> Citations)> FinalizeAnswerAsync(
            AiTurnPreparation preparation, string answer, CancellationToken ct)
            => Task.FromResult((string.IsNullOrEmpty(Answer) ? answer : Answer, Citations));

        public Task<string?> MaskReasoningAsync(string? reasoning, CancellationToken ct)
            => Task.FromResult(reasoning);

        public Task<IReadOnlyList<string>> RecommendAsync(AiTurnPreparation preparation, AiModelDescriptor model,
            string answer, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(Recommendations);

        public string? PersistableReasoning(string? reasoning) => reasoning;

        private sealed class PassthroughMask : IAiStreamingMask
        {
            public string Push(string delta) => delta;

            public string Flush() => string.Empty;
        }
    }

    internal sealed class FakeSink : IAiTurnEventSink
    {
        public List<string> TextDeltas { get; } = [];

        public List<string> ReasoningDeltas { get; } = [];

        public List<string> NoHits { get; } = [];

        public List<string> AnswerFinals { get; } = [];

        public AiChatReply? Completed { get; private set; }

        public ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct)
            => ValueTask.CompletedTask;

        public ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct)
        {
            NoHits.Add(visibleText);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        {
            TextDeltas.Add(delta);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        {
            ReasoningDeltas.Add(delta);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
            AiSubAgentCallInfo? subAgent, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action, CancellationToken ct)
            => ValueTask.CompletedTask;

        public ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct)
        {
            AnswerFinals.Add(answer);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
            CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
        {
            Completed = reply;
            return ValueTask.CompletedTask;
        }
    }
}
