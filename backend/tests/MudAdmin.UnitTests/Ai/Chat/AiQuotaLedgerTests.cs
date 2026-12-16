using NSubstitute;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Chat.Turns;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>配额账本口径（I-8）：双维度预扣、拒绝文案、归还失败告警不抛、零产出不结算。</summary>
public sealed class AiQuotaLedgerTests
{
    private static readonly AiModelDescriptor Model = new(1, "m1", "主力模型", null, "https://example.com",
        "m1", null, 60, 20, null, SupportsTools: false, IsDefault: true);

    [Fact]
    public async Task 预扣成功_返回实际模型与输入token()
    {
        var (ledger, resolver, reserver, counter) = Create();
        counter.Count("你好").Returns(7);

        var plan = Plan("你好");
        var reservation = await ledger.ReserveAsync(plan, default);

        Assert.Equal("m1", reservation.ModelKey);
        Assert.Equal(7, reservation.InputTokens);
        await reserver.Received(1).TryReserveAsync(7, "m1", Arg.Any<AiQuotaLimit>(), 7,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task token超限_抛配额错误并给出可操作文案()
    {
        var (ledger, _, reserver, _) = Create();
        reserver.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<AiQuotaLimit>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiQuotaReserveResult(false, "token", 3, 0));

        var exception = await Assert.ThrowsAsync<AiChatException>(() => ledger.ReserveAsync(Plan("你好"), default));

        Assert.Equal(AiChatErrorCodes.QuotaExceeded, exception.ErrorCode);
        Assert.Contains("token 已达上限", exception.Message);
    }

    [Fact]
    public async Task 次数超限_文案指向调用次数()
    {
        var (ledger, _, reserver, _) = Create();
        reserver.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<AiQuotaLimit>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiQuotaReserveResult(false, "call", 0, 100));

        var exception = await Assert.ThrowsAsync<AiChatException>(() => ledger.ReserveAsync(Plan("你好"), default));

        Assert.Contains("调用次数已达上限", exception.Message);
    }

    [Fact]
    public async Task 归还失败只告警不影响回复链路()
    {
        var (ledger, _, reserver, _) = Create();
        reserver.ReleaseAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("redis down"));

        await ledger.ReleaseAsync([new AiQuotaReservation("m1", 3)], default);

        await reserver.Received(1).ReleaseAsync(Arg.Any<long>(), "m1", 3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 输出为零或空模型键_跳过结算且不触碰存储()
    {
        var (ledger, _, reserver, _) = Create();

        await ledger.CommitOutputAsync("m1", 0, default);
        await ledger.CommitOutputAsync(string.Empty, 5, default);

        await reserver.DidNotReceive().RecordOutputAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    private static (AiQuotaLedger Ledger, IAiQuotaResolver Resolver, IAiQuotaReserver Reserver,
        IAiTokenCounter Counter) Create()
    {
        var resolver = Substitute.For<IAiQuotaResolver>();
        resolver.ResolveAsync(Arg.Any<AiQuotaSubject>(), Arg.Any<string>(), Arg.Any<bool>(),
            Arg.Any<CancellationToken>())
            .Returns(new AiQuotaLimit(100, 1000, AiQuotaSource.GlobalWildcard));
        var reserver = Substitute.For<IAiQuotaReserver>();
        reserver.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<AiQuotaLimit>(), Arg.Any<int>(),
            Arg.Any<CancellationToken>()).Returns(AiQuotaReserveResult.Ok());
        var counter = Substitute.For<IAiTokenCounter>();
        counter.Count(Arg.Any<string>()).Returns(3);
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(7L);
        var ledger = new AiQuotaLedger(resolver, reserver, counter, user,
            NullLogger<AiQuotaLedger>.Instance);
        return (ledger, resolver, reserver, counter);
    }

    private static AiTurnAttemptPlan Plan(string content)
        => new(null!, null!, Model, null, "default", new AiAgentModelParameters(), [],
            [new ChatMessage(ChatRole.User, content)], false, null!, null!);
}
