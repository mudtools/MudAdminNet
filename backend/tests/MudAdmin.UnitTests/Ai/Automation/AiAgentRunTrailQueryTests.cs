using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 运行轨迹读模型：先按运行行做归属可见性校验，再以执行身份读取轮次与提案；
/// 越权/不存在返回 null（与详情口径一致）。
/// </summary>
public sealed class AiAgentRunTrailQueryTests
{
    private const long OwnerUserId = 7;

    [Fact]
    public async Task 归属人可读完整轨迹()
    {
        var harness = Build(isAdmin: false, userId: OwnerUserId);
        harness.Store.GetDetailsAsync(1, Arg.Any<CancellationToken>()).Returns(harness.Details);

        var trail = await harness.Handler.Handle(new GetAiAgentRunTrailQuery(1), default);

        Assert.NotNull(trail);
        Assert.Equal("42:20261216093000", trail!.RunKey);
        Assert.Equal(9L, trail.AgentVersionId);
        Assert.Equal(2, trail.Turns.Count);
        Assert.Single(trail.Proposals);
        // 检索维度聚合：轮次只计 search_knowledge，精读计入「检索工具调用」但不计轮次
        Assert.Equal([AiRetrievalToolNames.SearchKnowledge, AiRetrievalToolNames.ReadChunk],
            trail.RetrievalToolCalls.Select(call => call.Name));
        Assert.Equal(1, trail.RetrievalRounds);
        Assert.Equal("查询订单", trail.ToolCalls[2].Name);
        // 轮次/提案按执行身份读取，不叠加当前用户过滤
        await harness.SessionStore.Received(1).GetTurnsAsync(OwnerUserId, "42:20261216093000",
            null, 100, Arg.Any<CancellationToken>());
        await harness.ActionStore.Received(1).ListBySessionAsync(OwnerUserId, "42:20261216093000",
            100, Arg.Any<CancellationToken>());
    }

    /// <summary>非归属人且非超管：与「不可见等价于不存在」一致返回 null。</summary>
    [Fact]
    public async Task 越权轨迹应返回空()
    {
        var harness = Build(isAdmin: false, userId: 99);
        harness.Store.GetDetailsAsync(1, Arg.Any<CancellationToken>()).Returns(harness.Details);

        var trail = await harness.Handler.Handle(new GetAiAgentRunTrailQuery(1), default);

        Assert.Null(trail);
        await harness.SessionStore.DidNotReceive().GetTurnsAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<int?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超管可审计他人轨迹并按执行身份读取()
    {
        var harness = Build(isAdmin: true, userId: 88);
        harness.Store.GetDetailsAsync(1, Arg.Any<CancellationToken>()).Returns(harness.Details with { ExecutedUserId = 5 });

        var trail = await harness.Handler.Handle(new GetAiAgentRunTrailQuery(1, TurnLimit: 5, ProposalLimit: 3),
            default);

        Assert.NotNull(trail);
        await harness.SessionStore.Received(1).GetTurnsAsync(5, "42:20261216093000", null, 5,
            Arg.Any<CancellationToken>());
        await harness.ActionStore.Received(1).ListBySessionAsync(5, "42:20261216093000", 3,
            Arg.Any<CancellationToken>());
    }

    /// <summary>条数上限封顶，避免详情页一次拉全表。</summary>
    [Fact]
    public async Task 轨迹条数上限封顶()
    {
        var harness = Build(isAdmin: true, userId: 88);
        harness.Store.GetDetailsAsync(1, Arg.Any<CancellationToken>()).Returns(harness.Details);

        await harness.Handler.Handle(new GetAiAgentRunTrailQuery(1, TurnLimit: 99999, ProposalLimit: 99999),
            default);

        await harness.SessionStore.Received(1).GetTurnsAsync(Arg.Any<long>(), Arg.Any<string>(), null,
            500, Arg.Any<CancellationToken>());
        await harness.ActionStore.Received(1).ListBySessionAsync(Arg.Any<long>(), Arg.Any<string>(), 500,
            Arg.Any<CancellationToken>());
    }

    private static Harness Build(bool isAdmin, long userId)
    {
        var runStore = Substitute.For<IAiAgentRunStore>();
        var sessionStore = Substitute.For<IAiChatSessionStore>();
        var actionStore = Substitute.For<IAiToolActionStore>();
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(isAdmin);
        user.UserId.Returns(userId);

        sessionStore.GetTurnsAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiSessionTurnsResult("42:20261216093000",
            [
                new AiSessionTurnItem(1, "user", "开始巡检", "m1", null, DateTime.UtcNow),
                new AiSessionTurnItem(2, "assistant", "结论：正常", "m1", null, DateTime.UtcNow)
            ], false));
        actionStore.ListBySessionAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns([new AiToolActionRecord(9, "42:20261216093000", OwnerUserId, "propose_document",
                "{}", "Pending", DateTime.UtcNow.AddHours(1), DateTime.UtcNow)]);

        var details = new AiAgentRunDetails(1, "42:20261216093000", 42, "每日巡检", "Succeeded",
            "creator", OwnerUserId, OwnerUserId, "42:20261216093000", 7, 9, 1, 2, 10, 200, 500,
            null, null, "结论：正常", null, null, "Delivered", DateTime.UtcNow,
            [new AiToolCallTrace(AiRetrievalToolNames.SearchKnowledge, null, 120),
                new AiToolCallTrace(AiRetrievalToolNames.ReadChunk, null, 80),
                new AiToolCallTrace("查询订单", "命中 3 条", 60)]);

        return new Harness(runStore, sessionStore, actionStore,
            new GetAiAgentRunTrailQueryHandler(runStore, sessionStore, actionStore, user), details);
    }

    private sealed record Harness(
        IAiAgentRunStore Store,
        IAiChatSessionStore SessionStore,
        IAiToolActionStore ActionStore,
        GetAiAgentRunTrailQueryHandler Handler,
        AiAgentRunDetails Details);
}
