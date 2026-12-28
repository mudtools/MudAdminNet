using MudAdmin.AI.Chat.Turns;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Chat;

public sealed class AiCompiledProbeRunnerTests
{
    private static AiChatCitation Citation(long chunkId, string fileName = "制度.md")
        => new(10, "知识库A", chunkId * 10, fileName, chunkId, (int)(chunkId % 100),
            $"片段 {chunkId} 正文摘录", 0.9);

    private static KnowledgeClaimItem Claim(long claimId, long chunkId, string quoteStatus = "exact")
        => new(claimId, chunkId, chunkId * 10, 10, $"事实主张 {claimId}：制度有效期为三年",
            "制度有效期为三年", 0, 8, quoteStatus, (int)(chunkId % 100), "制度.md");

    private static AiTurnPreparation Preparation(string retrievalMode = AiRetrievalModes.Agentic,
        IReadOnlyList<long>? knowledgeIds = null)
        => AiTurnEngineTests.Preparation(retrievalMode: retrievalMode,
            scope: new AiChatScope(AiChatScopeKinds.Agent, 1, knowledgeIds ?? [10L],
                new AiAgentKnowledgeConfig()));

    private static AiTurnAttemptPlan Plan(AiTurnPreparation preparation,
        out IKnowledgeRetriever retriever, out IAiKnowledgeClaimReader claimReader,
        bool enabled = true, int minClaims = 2)
    {
        var basePlan = AiTurnEngineTests.Plan(preparation: preparation);
        var baseScope = basePlan.AttemptScope;
        var r = Substitute.For<IKnowledgeRetriever>();
        var c = Substitute.For<IAiKnowledgeClaimReader>();
        r.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], [Citation(101), Citation(102)]));
        c.ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>())
            .Returns(new List<KnowledgeClaimItem> { Claim(1, 101), Claim(2, 101), Claim(3, 102) });
        var scope = new AiTurnAttemptScope
        {
            ToolScope = baseScope.ToolScope,
            ToolBudget = baseScope.ToolBudget,
            ToolTimeout = baseScope.ToolTimeout,
            ToolHardCap = baseScope.ToolHardCap,
            SubContext = baseScope.SubContext,
            SubAgentNames = baseScope.SubAgentNames,
            Retrieval = new AiRetrievalLedger(),
            AgenticOptions = new AiRagAgenticOptions
            {
                CompiledProbeEnabled = enabled,
                ProbeMinClaims = minClaims,
                ProbeTimeoutSeconds = 15
            },
            ProbeRetriever = r,
            ProbeClaimReader = c
        };
        retriever = r;
        claimReader = c;
        return basePlan with { AttemptScope = scope };
    }

    [Theory]
    [InlineData("基于证据得出的核心结论内容如下 [ID:1]。", 1, true)]
    [InlineData("核心要点如下：\n基于证据得出的核心结论内容如下 [ID:1]。", 1, true)]
    [InlineData("基于证据得出的核心结论内容 [ID:2]。\n补充说明另一项完整结论内容 [ID:1]。", 2, true)]
    [InlineData(null, 2, false)]
    [InlineData("", 2, false)]
    [InlineData("没有任何引用的普通回答内容", 2, false)]
    [InlineData("引用编号为零的结论句内容 [ID:0]。", 2, false)]
    [InlineData("引用编号越界的结论句内容 [ID:3]。", 2, false)]
    [InlineData("第一句结论已经引用证据编号 [ID:1]。第二句关键判断没有标注任何引用来源。", 2, false)]
    public void 回链校验规则(string? answer, int maxRefId, bool expected)
        => Assert.Equal(expected, AiCompiledProbeRunner.ValidateProbeAnswer(answer, maxRefId));

    [Fact]
    public async Task 探测命中且回链通过时按一二序号正式入账并返回合成答案()
    {
        var prep = Preparation();
        var plan = Plan(prep, out var retriever, out _);
        var runner = new AiTurnEngineTests.FakeRunner
        {
            RetrievalSceneInvoke = (_, _) => new AiModelRunResult(
                "基于证据得出的核心结论内容如下 [ID:1]。", null, 11, 7)
        };

        var result = await new AiCompiledProbeRunner().TryRunAsync(runner, prep, plan, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(11, result.InputTokens);
        Assert.Equal(7, result.OutputTokens);
        var snapshot = plan.AttemptScope.Retrieval.Snapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.Equal(101, snapshot[0].ChunkId);
        Assert.Equal(102, snapshot[1].ChunkId);
        Assert.Equal(1, runner.RetrievalSceneCount);
        Assert.Equal(0, runner.InvokeCount);
        await retriever.Received(1).RetrieveAsync(
            Arg.Is<AiKnowledgeRetrievalRequest>(r => r.JudgeIntent == prep.UserContent && r.UserId == 7),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 引用不足ProbeMinClaims时返回空且不调用模型不写账本()
    {
        var prep = Preparation();
        var plan = Plan(prep, out _, out var claimReader, minClaims: 5);
        claimReader.ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>())
            .Returns(new List<KnowledgeClaimItem> { Claim(1, 101), Claim(2, 102) });
        var runner = new AiTurnEngineTests.FakeRunner();

        var result = await new AiCompiledProbeRunner().TryRunAsync(runner, prep, plan, CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, runner.RetrievalSceneCount);
        Assert.Empty(plan.AttemptScope.Retrieval.Snapshot());
    }

    [Fact]
    public async Task 合成答案回链校验失败时返回空且不污染正式账本()
    {
        var prep = Preparation();
        var plan = Plan(prep, out _, out _);
        var runner = new AiTurnEngineTests.FakeRunner
        {
            RetrievalSceneInvoke = (_, _) => new AiModelRunResult(
                "第一句结论引用了正确编号 [ID:1]。第二句结论引用了不存在的编号 [ID:9]。", null, 5, 6)
        };

        var result = await new AiCompiledProbeRunner().TryRunAsync(runner, prep, plan, CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(1, runner.RetrievalSceneCount);
        Assert.Empty(plan.AttemptScope.Retrieval.Snapshot());
    }

    [Fact]
    public async Task 检索无命中或检索异常时回落常规检索路径()
    {
        var prep = Preparation();
        var emptyPlan = Plan(prep, out var emptyRetriever, out _);
        emptyRetriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], []));

        var runner = new AiTurnEngineTests.FakeRunner();
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, prep, emptyPlan, CancellationToken.None));
        Assert.Empty(emptyPlan.AttemptScope.Retrieval.Snapshot());

        var errorPlan = Plan(prep, out var errorRetriever, out _);
        errorRetriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiKnowledgeRetrievalResult>(new InvalidOperationException("向量库超时")));
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, prep, errorPlan, CancellationToken.None));
        Assert.Empty(errorPlan.AttemptScope.Retrieval.Snapshot());
        Assert.Equal(0, runner.RetrievalSceneCount);
    }

    [Fact]
    public async Task 前置条件不满足时不触发探测()
    {
        var runner = new AiTurnEngineTests.FakeRunner();

        var disabledPrep = Preparation();
        var disabledPlan = Plan(disabledPrep, out var disabledRetriever, out _, enabled: false);
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, disabledPrep, disabledPlan, CancellationToken.None));
        await disabledRetriever.DidNotReceive().RetrieveAsync(
            Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());

        var prefetchPrep = Preparation(retrievalMode: AiRetrievalModes.Prefetch);
        var prefetchPlan = Plan(prefetchPrep, out var prefetchRetriever, out _);
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, prefetchPrep, prefetchPlan, CancellationToken.None));
        await prefetchRetriever.DidNotReceive().RetrieveAsync(
            Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());

        var noKbPrep = Preparation(knowledgeIds: []);
        var noKbPlan = Plan(noKbPrep, out var noKbRetriever, out _);
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, noKbPrep, noKbPlan, CancellationToken.None));
        await noKbRetriever.DidNotReceive().RetrieveAsync(
            Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());

        var dirtyPrep = Preparation();
        var dirtyPlan = Plan(dirtyPrep, out var dirtyRetriever, out _);
        dirtyPlan.AttemptScope.Retrieval.Register(Citation(900), "已存在", "已存在内容");
        Assert.Null(await new AiCompiledProbeRunner().TryRunAsync(runner, dirtyPrep, dirtyPlan, CancellationToken.None));
        await dirtyRetriever.DidNotReceive().RetrieveAsync(
            Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 引擎非流式探测成功不预扣配额不写对话用量行且正常落库()
    {
        var prep = Preparation();
        var plan = Plan(prep, out _, out _);
        var runner = new AiTurnEngineTests.FakeRunner
        {
            RetrievalSceneInvoke = (_, _) => new AiModelRunResult(
                "直接命中编译证据的结论内容如下 [ID:1]。", null, 8, 4)
        };
        runner.Invoke["m1"] = () => new AiModelRunResult("常规模型回答", null, 1, 1);
        var ledger = new AiTurnEngineTests.FakeQuotaLedger();
        var recorder = new AiTurnEngineTests.FakeRecorder();
        var usage = new AiTurnEngineTests.FakeUsageWriter();
        var (engine, _) = AiTurnEngineTests.Create(runner, ledger, recorder, usage,
            planFactory: _ => plan);

        var reply = await engine.RunAsync(AiTurnEngineTests.Request(), new AiTurnEngineTests.FakeSink());

        Assert.Contains("直接命中编译证据的结论内容如下", reply.Content, StringComparison.Ordinal);
        Assert.Empty(ledger.Reserves);
        Assert.Empty(usage.Writes);
        Assert.Single(recorder.Appends);
        Assert.Equal(0, runner.InvokeCount);
        Assert.Equal(1, runner.RetrievalSceneCount);
    }

    [Fact]
    public async Task 引擎流式探测成功不预扣配额不写对话用量行且下发完成帧()
    {
        var prep = Preparation();
        var plan = Plan(prep, out _, out _);
        var runner = new AiTurnEngineTests.FakeRunner
        {
            RetrievalSceneInvoke = (_, _) => new AiModelRunResult(
                "直接命中编译证据的结论内容如下 [ID:1]。", null, 8, 4)
        };
        var ledger = new AiTurnEngineTests.FakeQuotaLedger();
        var recorder = new AiTurnEngineTests.FakeRecorder();
        var usage = new AiTurnEngineTests.FakeUsageWriter();
        var sink = new AiTurnEngineTests.FakeSink();
        var (engine, _) = AiTurnEngineTests.Create(runner, ledger, recorder, usage,
            planFactory: _ => plan);

        var reply = await engine.RunStreamAsync(AiTurnEngineTests.Request(), sink, CancellationToken.None);

        Assert.Contains("直接命中编译证据的结论内容如下", reply.Content, StringComparison.Ordinal);
        Assert.NotEmpty(sink.TextDeltas);
        Assert.Empty(ledger.Reserves);
        Assert.Empty(usage.Writes);
        Assert.Single(recorder.Appends);
        Assert.Equal(1, runner.RetrievalSceneCount);
    }
}
