using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Feedback;

/// <summary>
/// 回答反馈写命令口径：评级/标签/备注归一化、好评清空原因、归属强制覆盖、
/// 越权与不存在同语义、时间统一取自 TimeProvider，并确认两个命令都走事务管道。
/// </summary>
public sealed class AiFeedbackCommandTests
{
    private const string SessionId = "s-1";

    private static (SetAiTurnFeedbackCommandHandler Handler, IAiChatSessionStore Store,
        ICurrentUser User, FakeTimeProvider Clock) CreateSetter(bool stored = true)
    {
        var store = Substitute.For<IAiChatSessionStore>();
        store.SetTurnFeedbackAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
                Arg.Any<AiTurnFeedbackWrite>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(stored));
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(7L);
        var clock = new FakeTimeProvider(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        return (new SetAiTurnFeedbackCommandHandler(store, user, clock), store, user, clock);
    }

    private static (ClearAiTurnFeedbackCommandHandler Handler, IAiChatSessionStore Store, ICurrentUser User)
        CreateClearer(bool cleared = true)
    {
        var store = Substitute.For<IAiChatSessionStore>();
        store.ClearTurnFeedbackAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(cleared));
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(7L);
        return (new ClearAiTurnFeedbackCommandHandler(store, user), store, user);
    }

    private static Func<Task> Throws(SetAiTurnFeedbackCommandHandler handler, SetAiTurnFeedbackCommand command)
        => () => handler.Handle(command, default).AsTask();

    private static Func<Task> Throws(ClearAiTurnFeedbackCommandHandler handler, ClearAiTurnFeedbackCommand command)
        => () => handler.Handle(command, default).AsTask();

    private static async Task DidNotWriteFeedback(IAiChatSessionStore store)
        => await store.DidNotReceive().SetTurnFeedbackAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
            Arg.Any<AiTurnFeedbackWrite>(), Arg.Any<CancellationToken>());

    private static async Task DidNotClearFeedback(IAiChatSessionStore store)
        => await store.DidNotReceive().ClearTurnFeedbackAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task 好评_强制清空原因与备注并按当前用户写入()
    {
        var (handler, store, _, clock) = CreateSetter();

        var result = await handler.Handle(
            new SetAiTurnFeedbackCommand(SessionId, 3, AiFeedbackRatings.Good,
                ["incorrect"], "补充说明"), default);

        Assert.NotNull(result);
        Assert.Equal(AiFeedbackRatings.Good, result!.Rating);
        Assert.Empty(result.ReasonTags);
        Assert.Null(result.Comment);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, result.UpdateTime);
        await store.Received(1).SetTurnFeedbackAsync(7L, SessionId, 3,
            Arg.Is<AiTurnFeedbackWrite>(w => w.Rating == AiFeedbackRatings.Good
                                              && w.ReasonTags.Count == 0
                                              && w.Comment == null
                                              && w.FeedbackTimeUtc == clock.GetUtcNow().UtcDateTime),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 差评_标签去重保序且裁剪备注首尾空白()
    {
        var (handler, _, _, _) = CreateSetter();

        var result = await handler.Handle(new SetAiTurnFeedbackCommand(SessionId, 2, AiFeedbackRatings.Bad,
            [" incomplete ", AiFeedbackReasons.Incorrect, "incomplete", null!, "  "], "  答非所问  "), default);

        Assert.NotNull(result);
        Assert.Equal([AiFeedbackReasons.Incomplete, AiFeedbackReasons.Incorrect], result!.ReasonTags);
        Assert.Equal("答非所问", result.Comment);
    }

    [Fact]
    public async Task 未知原因标签_直接拒绝不静默丢弃()
    {
        var (handler, store, _, _) = CreateSetter();

        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Bad, ["wrong_tag"])));

        Assert.Contains("未知的原因标签", exception.Message);
        await DidNotWriteFeedback(store);
    }

    [Fact]
    public async Task 标签超过三个_拒绝()
    {
        var (handler, _, _, _) = CreateSetter();

        var tags = AiFeedbackReasons.All.Take(AiFeedbackReasons.MaxTagsPerFeedback + 1).ToList();
        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Bad, tags)));

        Assert.Contains("最多选择", exception.Message);
    }

    [Fact]
    public async Task 备注超长_拒绝()
    {
        var (handler, _, _, _) = CreateSetter();

        var exception = await Assert.ThrowsAsync<DomainException>(Throws(handler,
            new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Bad,
                [AiFeedbackReasons.Other], new string('字', AiFeedbackReasons.MaxCommentLength + 1))));

        Assert.Contains("备注不能超过", exception.Message);
    }

    [Fact]
    public async Task 非法评级_拒绝()
    {
        var (handler, _, _, _) = CreateSetter();

        await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, 1, "neutral")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task 轮次序号不合法_拒绝(int seq)
    {
        var (handler, _, _, _) = CreateSetter();

        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, seq, AiFeedbackRatings.Good)));
        Assert.Contains("轮次序号不合法", exception.Message);
    }

    [Fact]
    public async Task 会话标识不合法_拒绝()
    {
        var (handler, _, _, _) = CreateSetter();

        await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand("1:2", 1, AiFeedbackRatings.Good)));
    }

    [Fact]
    public async Task 未登录_拒绝且不落库()
    {
        var (handler, store, user, _) = CreateSetter();
        user.UserId.Returns((long?)null);

        await Assert.ThrowsAsync<NotLoginException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Good)));
        await DidNotWriteFeedback(store);
    }

    [Fact]
    public async Task 会话不存在或越权_按不存在处理()
    {
        var (handler, _, _, _) = CreateSetter(stored: false);

        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Good)));
        Assert.Contains("会话或轮次不存在", exception.Message);
    }

    [Fact]
    public async Task 清空成功_返回空并转发当前用户与会话()
    {
        var (handler, store, _) = CreateClearer();

        var result = await handler.Handle(new ClearAiTurnFeedbackCommand(SessionId, 4), default);

        Assert.Null(result);
        await store.Received(1).ClearTurnFeedbackAsync(7L, SessionId, 4, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 清空时轮次不存在_按不存在处理()
    {
        var (handler, _, _) = CreateClearer(cleared: false);

        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new ClearAiTurnFeedbackCommand(SessionId, 9)));
        Assert.Contains("会话或轮次不存在", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task 清空时轮次序号不合法_拒绝且不落库(int seq)
    {
        var (handler, store, _) = CreateClearer();

        var exception = await Assert.ThrowsAsync<DomainException>(
            Throws(handler, new ClearAiTurnFeedbackCommand(SessionId, seq)));
        Assert.Contains("轮次序号不合法", exception.Message);
        await DidNotClearFeedback(store);
    }

    [Fact]
    public async Task 清空未登录_拒绝()
    {
        var (handler, store, user) = CreateClearer();
        user.UserId.Returns((long?)null);

        await Assert.ThrowsAsync<NotLoginException>(
            Throws(handler, new ClearAiTurnFeedbackCommand(SessionId, 1)));
        await DidNotClearFeedback(store);
    }

    [Fact]
    public void 两个反馈命令都必须进入事务管道()
    {
        Assert.IsAssignableFrom<ITransactionalCommand>(new SetAiTurnFeedbackCommand(SessionId, 1, AiFeedbackRatings.Good));
        Assert.IsAssignableFrom<ITransactionalCommand>(new ClearAiTurnFeedbackCommand(SessionId, 1));
    }
}
