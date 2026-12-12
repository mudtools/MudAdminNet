using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Push;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Auth;

/// <summary>
/// 登录欢迎消息投递组件（docs/需求说明-01-系统基础设施.md）：
/// 票据一次性消费、文案按时区换算、失败静默（推送是旁路能力，绝不阻断长连接）。
/// 组件位于宿主程序集 <c>MudAdmin.Api</c>（SSE 只存在于宿主），故用例放在本程序集；全程离线、不连 Redis。
/// </summary>
[Trait("Category", "Component")]
public class LoginWelcomeNotifierTests
{
    /// <summary>固定时刻：UTC 15:00 = 东八区 23:00（用于验证时区换算而非服务器本地时区）</summary>
    private static readonly DateTimeOffset FixedUtc = new(2026, 1, 2, 15, 0, 0, TimeSpan.Zero);

    private static TimeProvider Clock()
    {
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(FixedUtc);
        return clock;
    }

    /// <summary>有状态票据：首次 <c>TakeAsync</c> 返回票据并清空（GETDEL 语义），再次调用未命中。</summary>
    private static ICacheStore TicketCache(string? ticket)
    {
        var cache = Substitute.For<ICacheStore>();
        var remaining = ticket;
        cache.TakeAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var value = remaining;
                remaining = null;
                return Task.FromResult(value);
            });
        return cache;
    }

    private static (LoginWelcomeNotifier Notifier, IPushSessionManager Push) Build(ICacheStore cache)
    {
        var push = Substitute.For<IPushSessionManager>();
        var notifier = new LoginWelcomeNotifier(cache, push,
            Options.Create(new DisplayOptions { TimeZone = "Asia/Shanghai" }), Clock(),
            NullLogger<LoginWelcomeNotifier>.Instance);
        return (notifier, push);
    }

    private static bool IsWelcomeTo(PushDto dto, long userId)
        => dto.UserIds is { Count: 1 } && dto.UserIds[0] == userId
           && dto.Payload.Type == PushType.Message
           && dto.Payload.Source == PushSource.Backend
           && dto.Payload.MessageId is null;

    [Fact]
    public async Task 有票时应投递一条本人欢迎消息()
    {
        var cache = TicketCache("1");
        var (notifier, push) = Build(cache);

        await notifier.TryDeliverAsync(1, "mud-admin-2026");

        await push.Received(1).PublishMessageAsync(
            Arg.Is<PushDto>(dto => IsWelcomeTo(dto, 1)
                                   && dto.Payload.Message == "晚上好，欢迎登录 MudAdmin.net"),
            Arg.Any<CancellationToken>());
        await cache.Received(1).TakeAsync<string>(CacheConstants.WelcomeTicket("mud-admin-2026", 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 只能消费当前客户端的票据()
    {
        var cache = TicketCache("1");
        var (notifier, _) = Build(cache);

        await notifier.TryDeliverAsync(1, "mud-biz-2026");

        // 票据键按客户端隔离：业务端只读业务端键，管理端票据不会被顺带消费
        await cache.Received(1).TakeAsync<string>(CacheConstants.WelcomeTicket("mud-biz-2026", 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 客户端标识缺失时不得触碰票据()
    {
        var cache = TicketCache("1");
        var (notifier, push) = Build(cache);

        await notifier.TryDeliverAsync(1, null);

        // 无法定位客户端时宁可不推送，也不能消费掉其他端的票据
        await cache.DidNotReceive().TakeAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await push.DidNotReceive().PublishMessageAsync(Arg.Any<PushDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无票时不得投递()
    {
        var (notifier, push) = Build(TicketCache(null));

        await notifier.TryDeliverAsync(1, "mud-admin-2026");

        await push.DidNotReceive().PublishMessageAsync(Arg.Any<PushDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 同票连续两次只投递一次()
    {
        var (notifier, push) = Build(TicketCache("1"));

        await notifier.TryDeliverAsync(1, "mud-admin-2026");
        await notifier.TryDeliverAsync(1, "mud-admin-2026");

        await push.Received(1).PublishMessageAsync(Arg.Any<PushDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 缓存异常不得抛出()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.TakeAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<string?>>(_ => throw new InvalidOperationException("缓存不可用"));
        var (notifier, push) = Build(cache);

        await notifier.TryDeliverAsync(1, "mud-admin-2026");

        await push.DidNotReceive().PublishMessageAsync(Arg.Any<PushDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文案只含时段问候与品牌名()
    {
        var (notifier, push) = Build(TicketCache("1"));

        await notifier.TryDeliverAsync(1, "mud-admin-2026");

        // 不拼接用户名/昵称/IP（源端文案同样只有时段 + 系统名），避免昵称等个人信息进入推送帧
        await push.Received(1).PublishMessageAsync(
            Arg.Is<PushDto>(dto => dto.Payload.Message!.StartsWith("晚上好，欢迎登录 ", StringComparison.Ordinal)
                                   && dto.Payload.Message.EndsWith("MudAdmin.net", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }
}
