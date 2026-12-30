using System.Collections.Concurrent;

using NSubstitute;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Runtime;
using MudAdmin.AI.Tools;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 统一状态机行为矩阵（I-2 / I-3 / I-4 / I-8）：准备一次、每尝试独立计划与预算、
/// 首帧前单层降级、配额归还/结算、用量与落库口径、预览旁路、流式中止收尾。
/// </summary>
public sealed class AiTurnEngineTests
{
    private static readonly AiPublishedAgent Agent = new(1, 2, "agent", "助手", null, 1, "hash",
        new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
            new AiAgentPromptSnapshot("k", 0, string.Empty), new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), []);

    private static readonly AiChatScope Scope = new(AiChatScopeKinds.Agent, 1, [],
        new AiAgentKnowledgeConfig());

    [Fact]
    public async Task 非流式agentic严格无命中_终帧短路为预设话术()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("模型答案", null, 5, 6);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var prep = Preparation(retrievalMode: AiRetrievalModes.Agentic,
            scope: new AiChatScope(AiChatScopeKinds.Agent, 1, [1], new AiAgentKnowledgeConfig { StrictNoHit = true }));
        var (engine, _) = Create(runner, ledger, recorder, usage, planFactory: _ => Plan(preparation: prep));

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal(StrictNoHitReply, reply.Content);
        Assert.Single(sink.NoHits);
        Assert.DoesNotContain(recorder.Appends, append => append.AssistantContent == "模型答案");
        Assert.Equal(StrictNoHitReply, Assert.Single(recorder.Appends).AssistantContent);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task 流式agentic严格无命中_丢弃半句输出并下发纠正帧()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelTextDelta("模型"),
            new AiModelTextDelta("答案"),
            new AiModelUsage(5, 6)
        ]);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var prep = Preparation(retrievalMode: AiRetrievalModes.Agentic,
            scope: new AiChatScope(AiChatScopeKinds.Agent, 1, [1], new AiAgentKnowledgeConfig { StrictNoHit = true }));
        var (engine, _) = Create(runner, ledger, recorder, usage, planFactory: _ => Plan(preparation: prep));

        var reply = await engine.RunStreamAsync(Request(), sink, CancellationToken.None);

        Assert.Equal(StrictNoHitReply, reply.Content);
        Assert.Equal([StrictNoHitReply], sink.AnswerFinals);
        Assert.Equal(StrictNoHitReply, Assert.Single(recorder.Appends).AssistantContent);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task agentic有命中_不触发严格无命中短路()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("命中回答", null, 5, 6);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var prep = Preparation(retrievalMode: AiRetrievalModes.Agentic,
            scope: new AiChatScope(AiChatScopeKinds.Agent, 1, [1], new AiAgentKnowledgeConfig { StrictNoHit = true }));
        var (engine, _) = Create(runner, ledger, recorder, usage, planFactory: _ =>
        {
            var plan = Plan(preparation: prep);
            plan.AttemptScope.Retrieval.RegisterRead(9, 8, 1, "库A", 1, "甲.md", null, null, "正文");
            return plan;
        });

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal("命中回答", reply.Content);
        Assert.Empty(sink.NoHits);
        Assert.Equal("命中回答", Assert.Single(recorder.Appends).AssistantContent);
    }

    [Fact]
    public async Task 流式agentic_引用绑定收到本轮检索账本()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session([new AiModelTextDelta("答案")]);
        var finalizer = new FakeFinalizer { Answer = "【1】答案" };
        AiTurnAttemptPlan? captured = null;
        var prep = Preparation(retrievalMode: AiRetrievalModes.Agentic);
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            finalizer: finalizer,
            planFactory: _ =>
            {
                captured = Plan(preparation: prep);
                return captured;
            });

        await engine.RunStreamAsync(Request(), new FakeSink());

        // 流式路径必须把本轮账本交给定稿层，否则 agentic 引用整体丢失
        Assert.NotNull(finalizer.LastRetrieval);
        Assert.Same(captured!.AttemptScope.Retrieval, finalizer.LastRetrieval);
    }

    private const string StrictNoHitReply = "未在已绑定知识库中找到相关内容，请补充资料或换一种问法。";

    internal static AiTurnPreparation Preparation(bool preview = false, string? noHitReply = null,
        string sessionId = "session-1", AiChatScope? scope = null, string retrievalMode = AiRetrievalModes.Prefetch)
        => new(sessionId, preview, "你好", null, [], Agent, scope ?? Scope, AiChatModes.Default,
            [], [], [], noHitReply, RetrievalMode: retrievalMode);

    internal static AiTurnAttemptPlan Plan(string modelKey = "m1", bool preview = false,
        AiTurnPreparation? preparation = null, IReadOnlyList<string>? fallbackChain = null,
        AiTurnCallContext? call = null, AiSubAgentCallContext? subContext = null,
        IReadOnlyDictionary<long, string>? subAgentNames = null, AiPushTurnHandle? push = null,
        AiModelSynthesisOptions? synthesis = null, IAiTurnRunHandle? run = null)
    {
        var prep = preparation ?? Preparation(preview);
        var model = new AiModelDescriptor(1, modelKey, $"模型{modelKey}", null, "https://example.com",
            modelKey, null, 60, 20, null, SupportsTools: false, IsDefault: true,
            FallbackChain: fallbackChain);
        return new AiTurnAttemptPlan(prep, call ?? new AiTurnCallContext(9, null, 0,
                AiTurnCallContext.DefaultMaxReferenceDepth, null, preview),
            model, "指令", AiChatModes.Default, new AiAgentModelParameters(), [], [],
            ContextReset: false, prep.Scope,
            new AiTurnAttemptScope
            {
                ToolScope = new AiTurnToolScope
                {
                    UserId = 7,
                    SessionId = prep.SessionId,
                    Proposals = new AiToolProposalState(),
                    DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
                    SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
                    SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
                    Retrieval = new AiRetrievalLedger()
                },
                ToolBudget = new AiToolTurnBudget(new AiToolRuntimeOptions()),
                ToolTimeout = TimeSpan.FromSeconds(30),
                ToolHardCap = 20000,
                SubContext = subContext,
                SubAgentNames = subAgentNames ?? new Dictionary<long, string>(),
                Retrieval = new AiRetrievalLedger(),
                Push = push,
                Run = run,
                Synthesis = synthesis ?? new AiModelSynthesisOptions { Enabled = false }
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
    public async Task 流式首个非空正文增量只记录一次首token()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelReasoningDelta("想"),
            new AiModelTextDelta("你"),
            new AiModelTextDelta("好")
        ]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter());
        using var metrics = new AiChatMetricsRecorder();

        await engine.RunStreamAsync(Request(), sink);

        var firstToken = Assert.Single(metrics.FirstTokens);
        Assert.Equal("m1", firstToken.ModelKey);
        Assert.False(firstToken.Degraded);
        Assert.True(firstToken.ElapsedMs >= 0);
    }

    [Fact]
    public async Task 纯推理流不产生首token样本()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session([new AiModelReasoningDelta("想")]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter());
        using var metrics = new AiChatMetricsRecorder();

        await engine.RunStreamAsync(Request(), sink);

        Assert.Empty(sink.TextDeltas);
        Assert.Empty(metrics.FirstTokens);
    }

    [Fact]
    public async Task 降级后首token标签取实际产出模型且标记降级()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => new AiModelStreamSession(null, null, new InvalidOperationException("boom"));
        runner.Stream["m2"] = () => Session([new AiModelTextDelta("降级回答")]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            fallbackKeys: ["m2"]);
        using var metrics = new AiChatMetricsRecorder();

        await engine.RunStreamAsync(Request(), sink);

        var firstToken = Assert.Single(metrics.FirstTokens);
        Assert.Equal("m2", firstToken.ModelKey);
        Assert.True(firstToken.Degraded);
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
        var citationFrame = Assert.Single(sink.CitationFrames);
        Assert.Single(citationFrame);
        Assert.Single(sink.Completed!.Citations!);
    }

    [Fact]
    public async Task 流式成功_按序下发正文推理与完成事件()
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

        // golden 基线：增量、思考、增量、完成；掩码无尾部残留，无推荐时不发推荐帧
        Assert.Equal(["delta:你", "reasoning:想", "delta:好", "done"], sink.Events);
    }

    [Fact]
    public async Task 流式工具调用_依次下发tool_call与tool_result阶段帧且提案只下发一次()
    {
        var plan = Plan();
        plan.AttemptScope.ToolScope.Proposals.SetPending(
            new AiPendingAction(1, "生成文档", "markdown", "摘要"));
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelToolStarted("c1", AiToolCatalog.ServerTimeToolName),
            new AiModelToolCompleted("c1")
        ]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            planFactory: _ => plan);

        await engine.RunStreamAsync(Request(), sink);

        var call = Assert.Single(sink.Phases, item => item.Phase == "tool_call");
        Assert.Equal("正在调用「服务器时间」", call.Text);
        var result = Assert.Single(sink.Phases, item => item.Phase == "tool_result");
        Assert.StartsWith("服务器时间完成（", result.Text);
        Assert.Null(result.SubAgent);
        var pending = Assert.Single(sink.PendingActions);
        Assert.Equal("生成文档", pending.Title);
        Assert.Null(plan.AttemptScope.ToolScope.Proposals.TakePending());
    }

    [Fact]
    public async Task 流式结构导航调用_阶段帧提示正在浏览文档目录()
    {
        var plan = Plan();
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelToolStarted("c1", AiRetrievalToolNames.NavigateTree),
            new AiModelToolCompleted("c1")
        ]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            planFactory: _ => plan);

        await engine.RunStreamAsync(Request(), sink);

        var call = Assert.Single(sink.Phases, item => item.Phase == "tool_call");
        Assert.Equal("正在浏览文档目录", call.Text);
    }

    [Fact]
    public async Task 流式子智能体调用_结果帧携带名称耗时与用量()
    {
        var subContext = new AiSubAgentCallContext(9, 1, "session-1", 8);
        subContext.EnqueueInvocation(new AiSubAgentCallInfo("数据分析师", 12, 5, 6));
        var plan = Plan(subContext: subContext,
            subAgentNames: new Dictionary<long, string> { [77] = "数据分析师" });
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session(
        [
            new AiModelToolStarted("c1", $"{AiToolCatalog.AgentToolPrefix}77"),
            new AiModelToolCompleted("c1")
        ]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            planFactory: _ => plan);

        await engine.RunStreamAsync(Request(), sink);

        var call = Assert.Single(sink.Phases, item => item.Phase == "tool_call");
        Assert.Equal("正在调用子智能体「数据分析师」", call.Text);
        var result = Assert.Single(sink.Phases, item => item.Phase == "tool_result");
        Assert.NotNull(result.SubAgent);
        Assert.Equal("数据分析师", result.SubAgent!.Name);
        Assert.Equal(5, result.SubAgent.InputTokens);
        Assert.Equal(6, result.SubAgent.OutputTokens);
        Assert.True(result.SubAgent.DurationMs >= 0);
        Assert.Contains("已调用子智能体「数据分析师」", result.Text);
        Assert.Contains("5/6 token", result.Text);
    }

    [Fact]
    public async Task 推荐问题_在完成前下发且仅一次()
    {
        var runner = new FakeRunner();
        runner.Stream["m1"] = () => Session([new AiModelTextDelta("答案")]);
        var finalizer = new FakeFinalizer();
        finalizer.Recommendations.AddRange(["问一", "问二"]);
        var sink = new FakeSink();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            finalizer: finalizer);

        await engine.RunStreamAsync(Request(), sink);

        Assert.Equal(["delta:答案", "recommendations:问一|问二", "done"], sink.Events);
        Assert.Equal(["问一", "问二"], sink.RecommendationFrames.Single());
    }

    [Fact]
    public async Task 根轮与无命中落库均标记为非子链路会话()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("回答", null, 5, 6);
        var recorder = new FakeRecorder();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), recorder, new FakeUsageWriter());

        await engine.RunAsync(Request(), new FakeSink());
        Assert.False(recorder.Appends.Single().IsSubAgentThread);

        var noHitRecorder = new FakeRecorder();
        var (noHitEngine, _) = Create(new FakeRunner(), new FakeQuotaLedger(), noHitRecorder,
            new FakeUsageWriter(), noHitReply: "未检索到知识");

        await noHitEngine.RunAsync(Request(), new FakeSink());
        Assert.False(noHitRecorder.Appends.Single().IsSubAgentThread);
    }

    [Fact]
    public async Task 自动运行请求落库应标记自动运行会话()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("回答", null, 1, 1);
        var recorder = new FakeRecorder();
        var autoRun = new AiAutoRunContext("42:20261216010203");
        var (engine, _) = Create(runner, new FakeQuotaLedger(), recorder, new FakeUsageWriter(),
            planFactory: _ => Plan(preparation: Preparation() with { AutoRun = autoRun }));
        var request = new AiChatRequest("session-1", [new AiChatMessage("user", "你好")], AutoRun: autoRun);

        await engine.RunAsync(request, new FakeSink());

        Assert.True(recorder.Appends.Single().IsAutomatedRun);
    }

    [Fact]
    public async Task 并发嵌套轮次_作用域实例互不共享且答案不串()
    {
        var plans = new ConcurrentBag<AiTurnAttemptPlan>();
        var runner = new FakeRunner { DelayMs = 10 };
        runner.InvokeByPlan = plan => new AiModelRunResult($"回答-{plan.Preparation.SessionId}", null, 1, 1);
        var planner = new FakePlanner(request =>
        {
            var plan = Plan(preparation: Preparation(sessionId: request.SessionId ?? "session-1"));
            plans.Add(plan);
            return plan;
        });
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var pipeline = new AiMiddlewarePipeline([], []);
        var fallback = new AiModelFallbackResolver(Substitute.For<IAiModelRegistry>(),
            NullLogger<AiModelFallbackResolver>.Instance);
        var sequencer = new AiTurnAnswerSequencer(runner, fallback, new FakeFinalizer(), new FakeUsageWriter(),
            recorder, pipeline, TimeProvider.System, NullLogger<AiTurnAnswerSequencer>.Instance);
        var pushCoordinator = new AiTurnPushCoordinator(NullLogger<AiTurnPushCoordinator>.Instance);
        var pump = new AiTurnStreamPump(planner, fallback, sequencer, ledger,
            TimeProvider.System, NullLogger<AiTurnStreamPump>.Instance);
        var engine = new AiTurnEngine(planner, fallback, ledger, sequencer, pushCoordinator, pump,
            Substitute.For<IIdGenerator>(), TimeProvider.System, NullLogger<AiTurnEngine>.Instance);

        var rootA = engine.RunAsync(new AiChatRequest("s-a", [new AiChatMessage("user", "你好")]),
            new FakeSink());
        var rootB = engine.RunAsync(new AiChatRequest("s-b", [new AiChatMessage("user", "你好")]),
            new FakeSink());
        var sub = engine.InvokeAsync(Agent, "输入", "session-1_agent_1",
            new AiSubAgentCallContext(9, 1, "session-1", 8));
        await Task.WhenAll(rootA, rootB, sub);

        Assert.Equal("回答-s-a", (await rootA).Content);
        Assert.Equal("回答-s-b", (await rootB).Content);
        Assert.Equal("回答-session-1_agent_1", (await sub).Text);

        // 每次尝试独立作用域：预算、提案槽位、子智能体上下文均不复用
        Assert.Equal(3, plans.Count);
        Assert.Equal(3, plans.Select(item => item.AttemptScope).Distinct().Count());
        Assert.Equal(3, plans.Select(item => item.AttemptScope.ToolScope.Proposals).Distinct().Count());
        Assert.Equal(3, plans.Select(item => item.AttemptScope.ToolBudget).Distinct().Count());
        Assert.Equal(3, recorder.Appends.Count);
        Assert.Equal(2, recorder.Appends.Count(item => !item.IsSubAgentThread));
        Assert.Single(recorder.Appends, item => item.IsSubAgentThread);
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
    public async Task 非流式直返表命中_跳过模型调用仍落库并写用量()
    {
        var runner = new FakeRunner();
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var plan = Plan() with { DirectReply = "直返答案" };
        var (engine, _) = Create(runner, ledger, recorder, usage, planFactory: _ => plan);

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal("直返答案", reply.Content);
        Assert.Equal(0, runner.InvokeCount);
        Assert.Empty(sink.NoHits);
        Assert.Equal("直返答案", Assert.Single(recorder.Appends).AssistantContent);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task 流式直返表命中_掩码滑窗后下发增量帧与完成帧()
    {
        var runner = new FakeRunner();
        var sink = new FakeSink();
        var plan = Plan() with { DirectReply = "直返答案" };
        var (engine, _) = Create(runner, new FakeQuotaLedger(), new FakeRecorder(), new FakeUsageWriter(),
            planFactory: _ => plan);

        var reply = await engine.RunStreamAsync(Request(), sink, CancellationToken.None);

        Assert.Equal("直返答案", reply.Content);
        Assert.Equal(["delta:直返答案", "done"], sink.Events);
    }

    [Fact]
    public async Task 非流式空正文启用终答合成_成功时累计用量并落库合成答案()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult(string.Empty, null, 5, 0);
        runner.WithoutToolsInvoke = (_, _) => new AiModelRunResult("合成答案", null, 2, 3);
        var plan = Plan(synthesis: new AiModelSynthesisOptions { Enabled = true });
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var (engine, _) = Create(runner, ledger, recorder, usage, planFactory: _ => plan);

        var reply = await engine.RunAsync(Request(), new FakeSink());

        Assert.Equal("合成答案", reply.Content);
        Assert.Equal(7, reply.InputTokens);
        Assert.Equal(3, reply.OutputTokens);
        Assert.Equal(3, ledger.Commits.Single().Output);
        Assert.Equal("合成答案", Assert.Single(recorder.Appends).AssistantContent);
    }

    [Fact]
    public async Task 非流式空正文终答合成失败_回落可读兜底文案()
    {
        var runner = new FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("   ", null, 5, 0);
        runner.WithoutToolsInvoke = (_, _) => new AiModelRunResult("   ", null, 2, 3);
        var plan = Plan(synthesis: new AiModelSynthesisOptions { Enabled = true });
        var recorder = new FakeRecorder();
        var (engine, _) = Create(runner, new FakeQuotaLedger(), recorder, new FakeUsageWriter(),
            planFactory: _ => plan);

        var reply = await engine.RunAsync(Request(), new FakeSink());

        Assert.Equal(AiTurnAnswerSequencer.SynthesisFailedFallbackReply, reply.Content);
        Assert.Equal(AiTurnAnswerSequencer.SynthesisFailedFallbackReply,
            Assert.Single(recorder.Appends).AssistantContent);
    }

    [Fact]
    public async Task 非流式Push优雅停止_步骤完成后在安全边界收口为停止话术()
    {
        var runner = new FakeRunner();
        var handle = await CreatePushHandleAsync();
        runner.Invoke["m1"] = () =>
        {
            handle.RequestStop(AiPushStopModes.Graceful);
            throw new InvalidOperationException("boom");
        };
        runner.Invoke["m2"] = () => new AiModelRunResult("降级回答", null, 3, 4);
        var ledger = new FakeQuotaLedger();
        var recorder = new FakeRecorder();
        var usage = new FakeUsageWriter();
        var sink = new FakeSink();
        var plan = Plan(fallbackChain: ["m2"], push: handle);
        var (engine, planner) = Create(runner, ledger, recorder, usage, fallbackKeys: ["m2"],
            planFactory: _ => plan);
        planner.FallbackTemplate = plan;

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, reply.Content);
        Assert.Equal(1, runner.InvokeCount);
        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, Assert.Single(recorder.Appends).AssistantContent);
        Assert.True(usage.Writes.Single().Success);
    }

    [Fact]
    public async Task 非流式Push立即停止_中断在途调用并按停止话术收口()
    {
        var runner = new FakeRunner();
        var handle = await CreatePushHandleAsync();
        runner.Invoke["m1"] = () =>
        {
            handle.RequestStop(AiPushStopModes.Immediate);
            throw new OperationCanceledException(handle.ImmediateStopToken);
        };
        var recorder = new FakeRecorder();
        var sink = new FakeSink();
        var plan = Plan(push: handle);
        var (engine, _) = Create(runner, new FakeQuotaLedger(), recorder, new FakeUsageWriter(),
            planFactory: _ => plan);

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, reply.Content);
        Assert.Equal(1, runner.InvokeCount);
        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, Assert.Single(recorder.Appends).AssistantContent);
    }

    [Fact]
    public async Task 交互立即停止_中断在途调用并按停止话术收口()
    {
        var runner = new FakeRunner();
        var handle = new FakeChatRunHandle();
        runner.Invoke["m1"] = () =>
        {
            handle.RequestStop(AiPushStopModes.Immediate);
            throw new OperationCanceledException(handle.ImmediateStopToken);
        };
        var recorder = new FakeRecorder();
        var sink = new FakeSink();
        var plan = Plan(run: handle);
        var (engine, _) = Create(runner, new FakeQuotaLedger(), recorder, new FakeUsageWriter(),
            planFactory: _ => plan);

        var reply = await engine.RunAsync(Request(), sink);

        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, reply.Content);
        Assert.Equal(1, runner.InvokeCount);
        Assert.Equal(AiTurnPushCoordinator.PushStoppedReply, Assert.Single(recorder.Appends).AssistantContent);
    }

    /// <summary>创建已登记的真实 Push 句柄（内存信号可驱动，存储侧用最小替代实现）。</summary>
    private static async Task<AiPushTurnHandle> CreatePushHandleAsync()
    {
        SysAiPushTurn? row = null;
        var store = Substitute.For<IAiPushTurnStore>();
        store.FindByRunIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(row));
        store.TryStartAsync(Arg.Any<SysAiPushTurn>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                row = call.Arg<SysAiPushTurn>();
                return Task.FromResult(true);
            });
        var runtime = new AiPushTurnRuntime(store, Substitute.For<IIdGenerator>(),
            Substitute.For<IAiChatSessionStore>(), Substitute.For<ICurrentUser>(), TimeProvider.System,
            Options.Create(new AiOptions()), NullLogger<AiPushTurnRuntime>.Instance);
        return await runtime.AttachAsync(1001, "session-1", 1, CancellationToken.None);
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

    internal static AiChatRequest Request(bool preview = false)
        => new(preview ? null : "session-1", [new AiChatMessage("user", "你好")],
            PreviewAgentVersionId: preview ? 1 : null);

    internal static (AiTurnEngine Engine, FakePlanner Planner) Create(FakeRunner runner,
        FakeQuotaLedger ledger, IAiTurnRecorder recorder, FakeUsageWriter usage,
        string? noHitReply = null, IReadOnlyList<string>? fallbackKeys = null, bool preview = false,
        FakeFinalizer? finalizer = null, Func<AiChatRequest, AiTurnAttemptPlan>? planFactory = null)
    {
        var planner = new FakePlanner(planFactory ?? (_ => Plan(preview: preview,
            preparation: Preparation(preview, noHitReply), fallbackChain: fallbackKeys)));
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
        var fallback = new AiModelFallbackResolver(fallbackRegistry,
            NullLogger<AiModelFallbackResolver>.Instance);
        var pipeline = new AiMiddlewarePipeline([], []);
        var resolvedFinalizer = finalizer ?? new FakeFinalizer();
        var sequencer = new AiTurnAnswerSequencer(runner, fallback, resolvedFinalizer, usage, recorder,
            pipeline, TimeProvider.System, NullLogger<AiTurnAnswerSequencer>.Instance);
        var pushCoordinator = new AiTurnPushCoordinator(NullLogger<AiTurnPushCoordinator>.Instance);
        var pump = new AiTurnStreamPump(planner, fallback, sequencer, ledger,
            TimeProvider.System, NullLogger<AiTurnStreamPump>.Instance);
        var engine = new AiTurnEngine(planner, fallback, ledger, sequencer, pushCoordinator, pump, ids,
            TimeProvider.System, NullLogger<AiTurnEngine>.Instance);
        return (engine, planner);
    }

    /// <summary>把事件序列包装为流会话；可选动作在消费完事件后触发（模拟上游中途取消）。</summary>
    internal static AiModelStreamSession Session(IReadOnlyList<AiModelStreamEvent> events,
        Action? onCompleted = null)
    {
        // 复刻真实执行器的首帧预取：返回的枚举器已停在首个事件上
        var enumerator = new AsyncEnumeratorStub<AiModelStreamEvent>(events, onCompleted);
        enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult();
        return new AiModelStreamSession(enumerator, null, null);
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

    internal sealed class FakePlanner(Func<AiChatRequest, AiTurnAttemptPlan> planFactory) : IAiTurnPlanner
    {
        /// <summary>降级重投复用的计划模板（保留 Push、合成等尝试作用域设置，与真实规划口径一致）。</summary>
        public AiTurnAttemptPlan? FallbackTemplate { get; set; }

        public AiChatRequest? LastRequest { get; private set; }

        public Task<(AiTurnPreparation Preparation, AiTurnAttemptPlan Plan)> PrepareAsync(AiChatRequest request,
            AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct)
        {
            LastRequest = request;
            var plan = planFactory(request);
            // 子轮按调用上下文重建归因，避免 fake 固定根轮
            if (call.IsSubAgentThread || call.ParentTurnId is not null)
            {
                plan = plan with { Call = call };
            }

            return Task.FromResult((plan.Preparation, plan));
        }

        public Task<AiTurnAttemptPlan> PrepareFallbackAsync(AiTurnPreparation preparation,
            AiModelDescriptor fallbackModel, AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker,
            CancellationToken ct)
        {
            var plan = FallbackTemplate is not null
                ? FallbackTemplate with { Model = fallbackModel }
                : Plan(fallbackModel.ModelKey, preparation.Preview, preparation);
            return Task.FromResult(plan);
        }
    }

    internal sealed class FakeRunner : IAiModelTurnRunner
    {
        public Dictionary<string, Func<AiModelRunResult>> Invoke { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Func<AiModelStreamSession>> Stream { get; } = new(StringComparer.Ordinal);

        public int InvokeCount { get; private set; }

        /// <summary>按尝试计划自定义非流式结果（并发场景下区分不同轮次）</summary>
        public Func<AiTurnAttemptPlan, AiModelRunResult>? InvokeByPlan { get; set; }

        /// <summary>模拟上游耗时以强制并发交错（毫秒）</summary>
        public int DelayMs { get; set; }

        public async Task<AiModelRunResult> InvokeAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            InvokeCount++;
            if (DelayMs > 0)
            {
                await Task.Delay(DelayMs, ct);
            }

            if (InvokeByPlan is not null)
            {
                return InvokeByPlan(plan);
            }

            var factory = Invoke.GetValueOrDefault(plan.Model.ModelKey)
                ?? (() => new AiModelRunResult("回答", null, 0, 0));
            return factory();
        }

        public async Task<AiModelStreamSession> OpenStreamAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            if (DelayMs > 0)
            {
                await Task.Delay(DelayMs, ct);
            }

            var factory = Stream.GetValueOrDefault(plan.Model.ModelKey)
                ?? (() => Session([]));
            return factory();
        }

        public Func<AiModelDescriptor, IReadOnlyList<ChatMessage>, AiModelRunResult>? WithoutToolsInvoke { get; set; }

        public Func<AiModelDescriptor, IReadOnlyList<ChatMessage>, AiModelRunResult>? RetrievalSceneInvoke { get; set; }

        public int WithoutToolsCount { get; private set; }

        public int RetrievalSceneCount { get; private set; }

        public Task<AiModelRunResult> InvokeWithoutToolsAsync(AiModelDescriptor model, string? instructions,
            IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
        {
            WithoutToolsCount++;
            var result = WithoutToolsInvoke?.Invoke(model, messages)
                ?? new AiModelRunResult("合成回答", null, 3, 2);
            return Task.FromResult(result);
        }

        public Task<AiModelRunResult> InvokeRetrievalSceneAsync(AiModelDescriptor model, long userId,
            string? instructions, IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
        {
            RetrievalSceneCount++;
            var result = RetrievalSceneInvoke?.Invoke(model, messages)
                ?? new AiModelRunResult("探测回答 [ID:1]", null, 3, 2);
            return Task.FromResult(result);
        }
    }

    internal sealed class FakeQuotaLedger : IAiQuotaLedger
    {
        private readonly object _gate = new();

        public List<AiQuotaReservation> Reserves { get; } = [];

        public List<IReadOnlyList<AiQuotaReservation>> Releases { get; } = [];

        public List<(string ModelKey, int Output)> Commits { get; } = [];

        public Task<AiQuotaReservation> ReserveAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            var reservation = new AiQuotaReservation(plan.Model.ModelKey, 1);
            lock (_gate)
            {
                Reserves.Add(reservation);
            }

            return Task.FromResult(reservation);
        }

        public Task ReleaseAsync(IReadOnlyList<AiQuotaReservation> reservations, CancellationToken ct)
        {
            lock (_gate)
            {
                Releases.Add(reservations.ToList());
            }

            return Task.CompletedTask;
        }

        public Task CommitOutputAsync(string modelKey, int outputTokens, CancellationToken ct)
        {
            lock (_gate)
            {
                Commits.Add((modelKey, outputTokens));
            }

            return Task.CompletedTask;
        }
    }

    internal sealed class FakeRecorder : IAiTurnRecorder
    {
        private readonly object _gate = new();

        public List<AiTurnAppend> Appends { get; } = [];

        public Task<AiChatTurnWriteResult?> AppendTurnAsync(AiTurnAppend append, CancellationToken ct)
        {
            // 并发轮次会同时收尾，写侧加锁保证记录不丢
            lock (_gate)
            {
                Appends.Add(append);
                // 稳定自增 seq：user=2n-1、assistant=2n（断言 done 帧元信息用）
                var seq = Appends.Count * 2;
                return Task.FromResult<AiChatTurnWriteResult?>(new AiChatTurnWriteResult(seq - 1, seq));
            }
        }
    }

    internal sealed class FakeUsageWriter : IAiChatUsageWriter
    {
        private readonly object _gate = new();

        public List<(bool Success, bool Stream, long StartedAt, int Input, int Output, string? DegradedFrom,
            AiTurnAttemptPlan Plan)> Writes
        { get; } = [];

        public Task WriteAsync(AiTurnAttemptPlan plan, bool success, bool stream, long startedAt, int inputTokens,
            int outputTokens, string? degradedFrom, CancellationToken ct)
        {
            lock (_gate)
            {
                Writes.Add((success, stream, startedAt, inputTokens, outputTokens, degradedFrom, plan));
            }

            return Task.CompletedTask;
        }
    }

    internal sealed class FakeFinalizer : IAiResponseFinalizer
    {
        public string Answer { get; set; } = string.Empty;

        public IReadOnlyList<AiChatCitation> Citations { get; set; } = [];

        public AiCitationAuditSummary? Audit { get; set; }

        /// <summary>最后一次定稿收到的检索账本（验证流式路径是否透传）。</summary>
        public AiRetrievalLedger? LastRetrieval { get; private set; }

        public List<string> Recommendations { get; } = [];

        public Task<string> MaskAsync(string content, CancellationToken ct) => Task.FromResult(content);

        public Task<IAiStreamingMask> StartStreamingMaskAsync(CancellationToken ct)
            => Task.FromResult<IAiStreamingMask>(new PassthroughMask());

        public Task<(string Answer, IReadOnlyList<AiChatCitation> Citations)> FinalizeAnswerAsync(
            AiTurnPreparation preparation, string answer, CancellationToken ct,
            AiRetrievalLedger? retrieval = null)
        {
            LastRetrieval = retrieval;
            return Task.FromResult((string.IsNullOrEmpty(Answer) ? answer : Answer, Citations));
        }

        public async Task<(string Answer, IReadOnlyList<AiChatCitation> Citations, AiCitationAuditSummary? Audit)>
            FinalizeAnswerWithAuditAsync(AiTurnPreparation preparation, string answer, CancellationToken ct,
                AiRetrievalLedger? retrieval = null)
        {
            var (boundAnswer, citations) = await FinalizeAnswerAsync(preparation, answer, ct, retrieval);
            return (boundAnswer, citations, Audit);
        }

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

    /// <summary>交互运行句柄假实现：仅覆盖护栏与引擎边界消费的最小信号面。</summary>
    internal sealed class FakeChatRunHandle : IAiTurnRunHandle
    {
        private CancellationTokenSource? _immediate;

        public long RunId => 99;
        public string Status { get; private set; } = "running";
        public string? StopMode { get; private set; }
        public bool IsStopRequested { get; private set; }
        public bool IsImmediateStop => _immediate?.IsCancellationRequested == true;
        public CancellationToken ImmediateStopToken => (_immediate ??= new CancellationTokenSource()).Token;
        public int AppendedCount => 0;

        public void SetStatus(string status) => Status = status;

        public Task MarkActiveAsync(CancellationToken ct) => Task.CompletedTask;

        /// <summary>graceful 只消费一次；用于验证步前收口语义。</summary>
        public bool TryConsumeGracefulStop()
        {
            if (!IsStopRequested || IsImmediateStop || StopMode != AiPushStopModes.Graceful)
            {
                return false;
            }

            IsStopRequested = false;
            return true;
        }

        public bool TryDequeuePendingInput(out string content)
        {
            content = string.Empty;
            return false;
        }

        public void RequestStop(string mode)
        {
            IsStopRequested = true;
            StopMode = mode;
            Status = "stopping";
            if (string.Equals(mode, AiPushStopModes.Immediate, StringComparison.Ordinal))
            {
                (_immediate ??= new CancellationTokenSource()).Cancel();
            }
        }
    }

    internal sealed class FakeSink : IAiTurnEventSink
    {
        public List<string> TextDeltas { get; } = [];

        public List<string> ReasoningDeltas { get; } = [];

        public List<string> NoHits { get; } = [];

        public List<string> AnswerFinals { get; } = [];

        public List<IReadOnlyList<AiChatCitation>> CitationFrames { get; } = [];

        public List<AiCitationAuditSummary?> AuditFrames { get; } = [];

        /// <summary>按到达顺序记录全部输出事件（帧序列 golden 基线用）</summary>
        public List<string> Events { get; } = [];

        public List<(string Phase, string? Text, AiSubAgentCallInfo? SubAgent)> Phases { get; } = [];

        public List<AiPendingAction> PendingActions { get; } = [];

        public List<IReadOnlyList<string>> RecommendationFrames { get; } = [];

        public AiChatReply? Completed { get; private set; }

        public ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        {
            Events.Add("context_reset");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct)
        {
            NoHits.Add(visibleText);
            Events.Add($"no_hit:{visibleText}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        {
            TextDeltas.Add(delta);
            Events.Add($"delta:{delta}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        {
            ReasoningDeltas.Add(delta);
            Events.Add($"reasoning:{delta}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
            AiSubAgentCallInfo? subAgent, CancellationToken ct)
        {
            Phases.Add((phase, text, subAgent));
            Events.Add($"phase:{phase}:{text}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action, CancellationToken ct)
        {
            PendingActions.Add(action);
            Events.Add("pending_action");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct)
        {
            AnswerFinals.Add(answer);
            Events.Add($"answer_final:{answer}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnCitationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<AiChatCitation> citations,
            AiCitationAuditSummary? audit, CancellationToken ct)
        {
            CitationFrames.Add(citations);
            AuditFrames.Add(audit);
            Events.Add($"citations:{citations.Count}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
            CancellationToken ct)
        {
            RecommendationFrames.Add(items);
            Events.Add($"recommendations:{string.Join("|", items)}");
            return ValueTask.CompletedTask;
        }

        public ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
        {
            Completed = reply;
            Events.Add("done");
            return ValueTask.CompletedTask;
        }
    }
}
