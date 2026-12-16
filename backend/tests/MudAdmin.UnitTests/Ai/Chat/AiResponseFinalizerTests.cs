using NSubstitute;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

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
    public async Task 思考落库默认关闭_开启后按上限截断()
    {
        var off = Create(persist: false);
        Assert.Null(off.PersistableReasoning("思考内容"));

        var on = Create(persist: true, maxPersistChars: 3);
        Assert.Equal("思考内", on.PersistableReasoning("思考内容"));
        Assert.Null(on.PersistableReasoning(null));
    }

    private static AiTurnPreparation Preparation(AiPublishedAgent? agentOverride = null,
        bool citations = false, string? noHitReply = null, IReadOnlyList<AiChatCitation>? citationsOverride = null)
    {
        var agent = agentOverride ?? Agent();
        var citationList = citationsOverride ?? (citations ? Citations() : []);
        return new AiTurnPreparation("session-1", false, "你好", null, [], agent, null!, "default",
            [], [], citationList, noHitReply, IsSubAgentThread: false);
    }

    private static AiPublishedAgent Agent(bool enabledRecommendation = true)
        => new(1, 2, "agent", "助手", null, 1, "hash",
            new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
                new AiAgentPromptSnapshot("k", 0, null), new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig
                {
                    QuestionRecommend = new AiAgentQuestionRecommend(enabledRecommendation)
                }),
            []);

    private static IReadOnlyList<AiChatCitation> Citations()
        => [new AiChatCitation(1, "库", 2, "文件", 3, 1, "片段", 0.9)];

    private static AiResponseFinalizer Create(IAiContentMasker? masker = null,
        IEnumerable<IAiCitationBinder>? binders = null, IEnumerable<IAiQuestionRecommender>? recommenders = null,
        bool enabled = true, bool persist = true, int maxPersistChars = 8_000)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Recommendation = new AiRecommendationOptions { Enabled = enabled },
            Reasoning = new AiReasoningOptions { Persist = persist, MaxPersistChars = maxPersistChars }
        });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(7L);
        return new AiResponseFinalizer(
            masker ?? PassthroughMasker.Instance,
            binders ?? [],
            recommenders ?? [],
            options,
            user,
            NullLogger<AiResponseFinalizer>.Instance);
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
