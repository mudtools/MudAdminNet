using NSubstitute;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 回答后处理口径（I-9 / I-10）：先掩码再绑定引用、绑定失败保留原答案、
/// 推荐开关与无命中短路、思考落库截断。
/// </summary>
public sealed class AiResponseFinalizerTests
{
    private static readonly AiModelDescriptor Model = new(1, "m1", "模型", null, "https://example.com",
        "m1", null, 60, 20, null, SupportsTools: false, IsDefault: true);

    [Fact]
    public async Task 掩码在引用绑定之前执行()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult(new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, [])));
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync("原文", Arg.Any<CancellationToken>()).Returns("掩码后");
        var finalizer = Create(masker, [binder]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        await binder.Received(1).BindAsync(Arg.Is<AiCitationBindRequest>(request =>
            request.Answer == "掩码后"), Arg.Any<CancellationToken>());
        Assert.Equal("掩码后", answer);
    }

    [Fact]
    public async Task 引用绑定失败_保留原答案与原引用()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns<AiCitationBindResult>(_ => throw new InvalidOperationException("bind down"));
        var finalizer = Create(PassthroughMasker.Instance, [binder]);
        var citations = Citations();

        var (answer, boundCitations) = await finalizer.FinalizeAnswerAsync(
            Preparation(citations: true, citationsOverride: citations), "答案", default);

        Assert.Equal("答案", answer);
        Assert.Single(boundCitations);
    }

    [Fact]
    public async Task 部署关闭推荐_不调用端口且空命中短路()
    {
        var recommender = Substitute.For<IAiQuestionRecommender>();
        var disabled = Create(recommenders: [recommender], enabled: false);

        Assert.Empty(await disabled.RecommendAsync(Preparation(), Model, "答案", default));
        Assert.Empty(await disabled.RecommendAsync(Preparation(noHitReply: "无命中"), Model, "答案", default));

        await recommender.DidNotReceive().RecommendAsync(Arg.Any<AiQuestionRecommendRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 智能体级关闭推荐_即使部署开启也不生成()
    {
        var agent = Agent(enabledRecommendation: false);
        var preparation = Preparation(agentOverride: agent);
        var recommender = Substitute.For<IAiQuestionRecommender>();
        var finalizer = Create(recommenders: [recommender]);

        Assert.Empty(await finalizer.RecommendAsync(preparation, Model, "答案", default));
        await recommender.DidNotReceive().RecommendAsync(Arg.Any<AiQuestionRecommendRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 思考落库关闭时不返回_开启后按上限截断()
    {
        var off = Create(persist: false);
        Assert.Null(off.PersistableReasoning("思考内容"));

        var on = Create(persist: true, maxPersistChars: 3);
        Assert.Equal("思考内", on.PersistableReasoning("思考内容"));
        Assert.Null(on.PersistableReasoning(null));
    }

    [Fact]
    public async Task 句级归因先于引用绑定且绑定层只处理标注后答案()
    {
        var annotator = Substitute.For<IAiSentenceCitationAnnotator>();
        annotator.AnnotateAsync(Arg.Any<AiSentenceCitationRequest>(), Arg.Any<CancellationToken>())
            .Returns("掩码后[ID:1]");
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, []));
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync("原文", Arg.Any<CancellationToken>()).Returns("掩码后");
        var finalizer = Create(masker, [binder], sentenceAnnotators: [annotator]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        Assert.Equal("掩码后[ID:1]", answer);
        await annotator.Received(1).AnnotateAsync(Arg.Is<AiSentenceCitationRequest>(request =>
            request.Answer == "掩码后" && request.Injected.Count == 1), Arg.Any<CancellationToken>());
        await binder.Received(1).BindAsync(Arg.Is<AiCitationBindRequest>(request =>
            request.Answer == "掩码后[ID:1]"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 句级归因失败应降级为原文并继续绑定()
    {
        var annotator = Substitute.For<IAiSentenceCitationAnnotator>();
        annotator.AnnotateAsync(Arg.Any<AiSentenceCitationRequest>(), Arg.Any<CancellationToken>())
            .Returns<string>(_ => throw new InvalidOperationException("annotate down"));
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, []));
        var finalizer = Create(PassthroughMasker.Instance, [binder], sentenceAnnotators: [annotator]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        Assert.Equal("原文", answer);
        await binder.Received(1).BindAsync(Arg.Is<AiCitationBindRequest>(request =>
            request.Answer == "原文"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 本轮无注入引用时应剥离模型模仿历史的裸引用编号()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        var finalizer = Create(PassthroughMasker.Instance, [binder]);

        var (answer, citations) = await finalizer.FinalizeAnswerAsync(
            Preparation(citations: false), "依据[3][1]可知，负数[-1]与年份[2026]保留。", default);

        Assert.Equal("依据可知，负数[-1]与年份[2026]保留。", answer);
        Assert.Empty(citations);
        await binder.DidNotReceive().BindAsync(
            Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 句级Claim过滤先于句级归因且绑定层只处理过滤后答案()
    {
        var claimFilter = Substitute.For<IAiClaimFilter>();
        claimFilter.FilterAsync(Arg.Any<AiClaimFilterRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiClaimFilterResult("过滤后", 2, 1, false));
        var annotator = Substitute.For<IAiSentenceCitationAnnotator>();
        annotator.AnnotateAsync(Arg.Any<AiSentenceCitationRequest>(), Arg.Any<CancellationToken>())
            .Returns("过滤后[ID:1]");
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, []));
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync("原文", Arg.Any<CancellationToken>()).Returns("掩码后");
        var finalizer = Create(masker, [binder], sentenceAnnotators: [annotator], claimFilters: [claimFilter]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        Assert.Equal("过滤后[ID:1]", answer);
        await claimFilter.Received(1).FilterAsync(Arg.Is<AiClaimFilterRequest>(request =>
            request.Answer == "掩码后" && request.Evidence.Count == 1), Arg.Any<CancellationToken>());
        await annotator.Received(1).AnnotateAsync(Arg.Is<AiSentenceCitationRequest>(request =>
            request.Answer == "过滤后"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 句级Claim过滤失败应降级为原文并继续归因绑定()
    {
        var claimFilter = Substitute.For<IAiClaimFilter>();
        claimFilter.FilterAsync(Arg.Any<AiClaimFilterRequest>(), Arg.Any<CancellationToken>())
            .Returns<AiClaimFilterResult>(_ => throw new InvalidOperationException("claim down"));
        var annotator = Substitute.For<IAiSentenceCitationAnnotator>();
        annotator.AnnotateAsync(Arg.Any<AiSentenceCitationRequest>(), Arg.Any<CancellationToken>())
            .Returns("原文[ID:1]");
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, []));
        var finalizer = Create(PassthroughMasker.Instance, [binder], sentenceAnnotators: [annotator],
            claimFilters: [claimFilter]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        Assert.Equal("原文[ID:1]", answer);
        await annotator.Received(1).AnnotateAsync(Arg.Is<AiSentenceCitationRequest>(request =>
            request.Answer == "原文"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Warning提示应在句级归因与引用绑定之后追加()
    {
        var claimFilter = Substitute.For<IAiClaimFilter>();
        claimFilter.FilterAsync(Arg.Any<AiClaimFilterRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiClaimFilterResult("过滤后", 1, 0, false, "warning", ["未证实说法"]));
        var annotator = Substitute.For<IAiSentenceCitationAnnotator>();
        annotator.AnnotateAsync(Arg.Any<AiSentenceCitationRequest>(), Arg.Any<CancellationToken>())
            .Returns("过滤后[ID:1]");
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new AiCitationBindResult(
                callInfo.Arg<AiCitationBindRequest>().Answer, []));
        var finalizer = Create(PassthroughMasker.Instance, [binder], sentenceAnnotators: [annotator],
            claimFilters: [claimFilter]);

        var (answer, _) = await finalizer.FinalizeAnswerAsync(Preparation(citations: true), "原文", default);

        // 提示文案不得先于句级归因进入正文，否则提示本身可能被自动挂上引用。
        Assert.StartsWith("过滤后[ID:1]", answer, StringComparison.Ordinal);
        Assert.Contains("未证实说法", answer, StringComparison.Ordinal);
        await annotator.Received(1).AnnotateAsync(
            Arg.Is<AiSentenceCitationRequest>(request => request.Answer == "过滤后"),
            Arg.Any<CancellationToken>());
        await binder.Received(1).BindAsync(
            Arg.Is<AiCitationBindRequest>(request => request.Answer == "过滤后[ID:1]"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task agentic模式_用检索账本按编号重建injected交绑定层()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var request = callInfo.Arg<AiCitationBindRequest>();
                return new AiCitationBindResult(request.Answer, request.Injected.ToArray());
            });
        var finalizer = Create(PassthroughMasker.Instance, [binder]);
        var ledger = new AiRetrievalLedger();
        var first = ledger.Register(
            new AiChatCitation(10, "库A", 20, "甲.md", 30, 2, "片段一", 0.9, "CODE-A"), "片段一", "正文一");
        var second = ledger.RegisterRead(31, 21, 11, "库B", 3, "乙.md", "CODE-B", "第3节", "正文二");

        var (answer, citations) = await finalizer.FinalizeAnswerAsync(
            Preparation(retrievalMode: AiRetrievalModes.Agentic), "答案[ID:2]", default, ledger);

        Assert.Equal("答案[ID:2]", answer);
        Assert.Equal([first.Entry.ChunkId, second.Entry.ChunkId], citations.Select(citation => citation.ChunkId));
        Assert.Equal(["库A", "库B"], citations.Select(citation => citation.KnowledgeName));
        await binder.Received(1).BindAsync(Arg.Is<AiCitationBindRequest>(request =>
            request.Injected.Count == 2
            && request.Injected[0].ChunkId == first.Entry.ChunkId
            && request.Injected[1].ChunkId == second.Entry.ChunkId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task prefetch模式_忽略检索账本仍用注入引用()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var request = callInfo.Arg<AiCitationBindRequest>();
                return new AiCitationBindResult(request.Answer, request.Injected.ToArray());
            });
        var finalizer = Create(PassthroughMasker.Instance, [binder]);
        var ledger = new AiRetrievalLedger();
        ledger.Register(new AiChatCitation(10, "库A", 20, "甲.md", 30, 2, "片段一", 0.9), "片段一", "正文一");
        var injected = Citations();

        var (_, citations) = await finalizer.FinalizeAnswerAsync(
            Preparation(retrievalMode: AiRetrievalModes.Prefetch, citationsOverride: injected), "答案", default,
            ledger);

        Assert.Equal([injected[0].ChunkId], citations.Select(citation => citation.ChunkId));
        await binder.Received(1).BindAsync(Arg.Is<AiCitationBindRequest>(request =>
            request.Injected.Count == 1 && request.Injected[0].ChunkId == injected[0].ChunkId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 引用审计在绑定后执行且strict档剔除未核实标记与引用()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiCitationBindResult("结论[1]，旁证[2]", Citations()));
        var auditor = Substitute.For<IAiCitationAudit>();
        auditor.AuditAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<AiChatCitation>>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiCitationAuditResult(
                new[] { new AiCitationAuditItem(1, true), new AiCitationAuditItem(2, false) },
                new AiCitationAuditSummary(2, 1, 1, AiCitationAuditModes.Strict)));
        var finalizer = Create(PassthroughMasker.Instance, [binder], citationAudits: [auditor],
            citationAuditOptions: new AiRagCitationAuditOptions { Mode = AiCitationAuditModes.Strict });

        var (answer, citations, audit) = await finalizer.FinalizeAnswerWithAuditAsync(
            Preparation(citations: true), "原始", default);

        Assert.Equal("结论[1]，旁证", answer);
        Assert.Single(citations);
        Assert.NotNull(audit);
        Assert.Equal(1, audit!.Verified);
        await auditor.Received(1).AuditAsync("结论[1]，旁证[2]", Arg.Any<IReadOnlyList<AiChatCitation>>(),
            AiCitationAuditModes.Strict, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task warn档保留全部引用并只带审计摘要()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiCitationBindResult("结论[1]，旁证[2]", TwoCitations()));
        var auditor = Substitute.For<IAiCitationAudit>();
        auditor.AuditAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<AiChatCitation>>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiCitationAuditResult(
                new[] { new AiCitationAuditItem(1, true), new AiCitationAuditItem(2, false) },
                new AiCitationAuditSummary(2, 1, 1, AiCitationAuditModes.Warn)));
        var finalizer = Create(PassthroughMasker.Instance, [binder], citationAudits: [auditor]);

        var (answer, citations, audit) = await finalizer.FinalizeAnswerWithAuditAsync(
            Preparation(citations: true), "原始", default);

        Assert.Equal("结论[1]，旁证[2]", answer);
        Assert.Equal(2, citations.Count);
        Assert.Equal(AiCitationAuditModes.Warn, audit!.Mode);
    }

    [Fact]
    public async Task 审计失败不阻断下发且按未审计处理()
    {
        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiCitationBindResult("结论[1]", Citations()));
        var auditor = Substitute.For<IAiCitationAudit>();
        auditor.AuditAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<AiChatCitation>>(), Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns<AiCitationAuditResult>(_ => throw new InvalidOperationException("audit down"));
        var finalizer = Create(PassthroughMasker.Instance, [binder], citationAudits: [auditor]);

        var (answer, citations, audit) = await finalizer.FinalizeAnswerWithAuditAsync(
            Preparation(citations: true), "原始", default);

        Assert.Equal("结论[1]", answer);
        Assert.Single(citations);
        Assert.Null(audit);
    }

    private static AiTurnPreparation Preparation(AiPublishedAgent? agentOverride = null,
        bool citations = false, string? noHitReply = null, IReadOnlyList<AiChatCitation>? citationsOverride = null,
        string? retrievalMode = null)
    {
        var agent = agentOverride ?? Agent();
        var citationList = citationsOverride ?? (citations ? Citations() : []);
        return new AiTurnPreparation("session-1", false, "你好", null, [], agent, null!, "default",
            [], [], citationList, noHitReply, RetrievalMode: retrievalMode ?? AiRetrievalModes.Prefetch);
    }

    private static AiPublishedAgent Agent(bool enabledRecommendation = true)
        => new(1, 2, "agent", "助手", null, 1, "hash",
            new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
                new AiAgentPromptSnapshot("k", 0, string.Empty), new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig
                {
                    QuestionRecommend = new AiAgentQuestionRecommend(enabledRecommendation)
                }),
            []);

    private static IReadOnlyList<AiChatCitation> Citations()
        => [new AiChatCitation(1, "库", 2, "文件", 3, 1, "片段", 0.9)];

    private static IReadOnlyList<AiChatCitation> TwoCitations()
        => [Citations()[0], new AiChatCitation(2, "库", 2, "文件", 4, 2, "片段二", 0.8)];

    private static AiResponseFinalizer Create(IAiContentMasker? masker = null,
        IEnumerable<IAiCitationBinder>? binders = null, IEnumerable<IAiQuestionRecommender>? recommenders = null,
        bool enabled = true, bool persist = true, int maxPersistChars = 8_000,
        IEnumerable<IAiSentenceCitationAnnotator>? sentenceAnnotators = null,
        IEnumerable<IAiClaimFilter>? claimFilters = null,
        IEnumerable<IAiCitationAudit>? citationAudits = null,
        AiRagCitationAuditOptions? citationAuditOptions = null)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Recommendation = new AiRecommendationOptions { Enabled = enabled },
            Reasoning = new AiReasoningOptions { Persist = persist, MaxPersistChars = maxPersistChars },
            Rag = new AiRagOptions { CitationAudit = citationAuditOptions ?? new AiRagCitationAuditOptions() }
        });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(7L);
        return new AiResponseFinalizer(
            masker ?? PassthroughMasker.Instance,
            binders ?? [],
            recommenders ?? [],
            options,
            user,
            NullLogger<AiResponseFinalizer>.Instance,
            sentenceAnnotators ?? [],
            claimFilters ?? [],
            citationAudits ?? []);
    }

    private sealed class PassthroughMasker : IAiContentMasker
    {
        public static readonly PassthroughMasker Instance = new();

        public Task<string> MaskAsync(string content, CancellationToken ct = default)
            => Task.FromResult(content);

        public Task<IAiStreamingMask> StartAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
