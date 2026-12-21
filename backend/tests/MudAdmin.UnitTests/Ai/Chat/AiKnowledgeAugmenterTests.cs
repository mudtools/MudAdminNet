using NSubstitute;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 知识检索阶段行为（I-6）：严格无命中短路、作用域白名单重建、引用脱敏、上下文编号与降级容错。
/// </summary>
public sealed class AiKnowledgeAugmenterTests
{
    private static AiChatCitation Citation(long knowledgeId, string name = "知识库", string snippet = "片段")
        => new(knowledgeId, name, 10, "文件A", 1, 1, snippet, 0.9);

    private static AiChatScope Scope(AiAgentKnowledgeConfig config, long scopeId = 10,
        IReadOnlyList<long>? knowledgeIds = null)
        => new(AiChatScopeKinds.Agent, scopeId, knowledgeIds ?? [10], config);

    private static AiKnowledgeAugmenter Create(
        IEnumerable<IKnowledgeRetriever>? retrievers = null,
        IEnumerable<IQueryCondenser>? condensers = null,
        IEnumerable<IQueryExpander>? expanders = null,
        IAiContentMasker? masker = null,
        AiOptions? options = null,
        long? userId = 7)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions { Enabled = true });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        var passthrough = masker ?? Substitute.For<IAiContentMasker>();
        if (masker is null)
        {
            passthrough.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => ci.ArgAt<string>(0));
        }

        return new AiKnowledgeAugmenter(retrievers ?? [], condensers ?? [], expanders ?? [],
            Substitute.For<IAiChatSessionStore>(), passthrough,
            monitor, user, NullLogger<AiKnowledgeAugmenter>.Instance);
    }

    private static (AiPublishedAgent Agent, AiTurnPreparedInput Input) Context()
    {
        var agent = new AiPublishedAgent(1, 2, "a", "助手", null, 1, "hash",
            new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
                new AiAgentPromptSnapshot("k", 0, string.Empty), new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), [10]);
        var input = new AiTurnPreparedInput("你好", [], string.Empty, false, "session-1", 1, null, null, null, null);
        return (agent, input);
    }

    private static AiModelDescriptor Model()
        => new(1, "m1", "模型", null, "https://example.com", "m1", null, 60, 20, null,
            SupportsTools: false, IsDefault: true);

    [Fact]
    public async Task 严格无命中返回短路回复()
    {
        var augmenter = Create();
        var (agent, input) = Context();
        var scope = Scope(new AiAgentKnowledgeConfig(StrictNoHit: true, NoHitReply: "没查到"));

        var result = await augmenter.AugmentAsync(agent, scope, input, Model(), default);

        Assert.Equal("没查到", result.NoHitReply);
        Assert.Empty(result.Context);
    }

    [Fact]
    public async Task 停用作用域按降级文案短路且不调用检索()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        var augmenter = Create(retrievers: [retriever]);
        var (agent, input) = Context();
        var scope = Scope(new AiAgentKnowledgeConfig()) with { IsDegraded = true };

        var result = await augmenter.AugmentAsync(agent, scope, input, Model(), default);

        Assert.NotNull(result.NoHitReply);
        await retriever.DidNotReceive().RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 命中后按引用重建上下文并标注编号()
    {
        var citation = Citation(10);
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], [citation],
                [new AiKnowledgeContextBlock(0, "正文")]));
        var augmenter = Create(retrievers: [retriever]);
        var (agent, input) = Context();

        var result = await augmenter.AugmentAsync(agent, Scope(new AiAgentKnowledgeConfig()),
            input, Model(), default);

        var context = Assert.Single(result.Context);
        Assert.StartsWith("<knowledge_context>", context.Content);
        Assert.Contains("[ID:1]", context.Content);
        Assert.EndsWith(AiKnowledgeAugmenter.CitationPromptSpec, context.Content);
        var loaded = Assert.Single(result.Citations);
        Assert.Equal("知识库", loaded.KnowledgeName);
    }

    [Fact]
    public async Task 越界引用被剔除且缺少正文块时按无命中处理()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], [Citation(99)], null));
        var augmenter = Create(retrievers: [retriever]);
        var (agent, input) = Context();

        var result = await augmenter.AugmentAsync(agent,
            Scope(new AiAgentKnowledgeConfig(StrictNoHit: true)), input, Model(), default);

        Assert.NotNull(result.NoHitReply);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task 检索异常按非严格引导语降级()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<AiKnowledgeRetrievalResult>>(_ => throw new InvalidOperationException("向量服务抖动"));
        var augmenter = Create(retrievers: [retriever]);
        var (agent, input) = Context();

        var result = await augmenter.AugmentAsync(agent, Scope(new AiAgentKnowledgeConfig()),
            input, Model(), default);

        Assert.Null(result.NoHitReply);
        Assert.Contains("未在知识库中检索到相关内容", Assert.Single(result.Context).Content);
    }
}
