using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Identity.Authentication;

/// <summary>
/// 登录欢迎票据（docs/需求说明-01-系统基础设施.md）：
/// 只在 <see cref="LoginTokenIssuer"/> 这一漏斗写入，一次性、带 TTL、写失败不影响登录。
/// </summary>
public class LoginWelcomeTicketTests
{
    private static IClientPolicyReader PolicyReader()
    {
        var reader = Substitute.For<IClientPolicyReader>();
        reader.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ClientPolicy("c1", true, [], [])
            {
                GrantTypes = ["password"],
                DeviceType = "pc",
                ActiveTimeout = 1800,
                Timeout = 86400
            });
        return reader;
    }

    private static (LoginTokenIssuer Issuer, ICacheStore Cache, ITokenService Tokens) Build(ICacheStore? cache = null)
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(), Arg.Any<long>(),
            Arg.Any<CancellationToken>()).Returns("access");
        tokens.CreateRefreshToken().Returns("refresh");

        var store = cache ?? Substitute.For<ICacheStore>();
        var issuer = new LoginTokenIssuer(tokens, TimeProvider.System, store, PolicyReader(),
            NullLogger<LoginTokenIssuer>.Instance);
        return (issuer, store, tokens);
    }

    private static LoginUser User(long? userId = 100)
        => new() { UserId = userId, UserType = "sys_user", Username = "tester" };

    [Fact]
    public async Task 登录签发应写入带TTL的一次性票据()
    {
        var (issuer, cache, _) = Build();

        await issuer.IssueAsync(User(), "c1", null, null);

        await cache.Received(1).SetAsync(
            CacheConstants.WelcomeTicket("c1", 100),
            "1",
            TimeSpan.FromSeconds(120),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 用户标识缺失时不得写入票据()
    {
        var (issuer, cache, _) = Build();

        await issuer.IssueAsync(User(userId: null), "c1", null, null);

        await cache.DidNotReceive().SetAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 客户端标识缺失时不得写入票据()
    {
        var (issuer, cache, _) = Build();

        await issuer.IssueAsync(User(), "", null, null);

        // 无客户端标识无法定位建连端，写票只会在其他端被误消费
        await cache.DidNotReceive().SetAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 创建访问令牌前应设置真实客户端与设备字段()
    {
        var (issuer, _, tokens) = Build();
        var user = User();
        user.ClientId = "stale-client";
        user.ClientKey = "stale-client";
        user.DeviceType = "app";
        user.DeviceId = "stale-device";
        user.ClientVersion = "0.1.0";

        LoginUser? snapshot = null;
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), "c1", Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var source = call.Arg<LoginUser>();
                snapshot = new LoginUser
                {
                    ClientId = source.ClientId,
                    ClientKey = source.ClientKey,
                    DeviceType = source.DeviceType,
                    DeviceId = source.DeviceId,
                    ClientVersion = source.ClientVersion
                };
                return Task.FromResult("access");
            });

        await issuer.IssueAsync(user, "c1", "device-1", "2.0.0");

        Assert.NotNull(snapshot);
        Assert.Equal("c1", snapshot.ClientId);
        Assert.Equal("c1", snapshot.ClientKey);
        Assert.Equal("pc", snapshot.DeviceType);
        Assert.Equal("device-1", snapshot.DeviceId);
        Assert.Equal("2.0.0", snapshot.ClientVersion);
    }

    [Fact]
    public async Task 票据写入失败不得影响登录结果()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.When(c => c.SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>()))
            .Do(_ => throw new InvalidOperationException("缓存不可用"));
        var (issuer, _, _) = Build(cache);

        var vo = await issuer.IssueAsync(User(), "c1", null, null);

        // 推送是旁路能力：缓存抖动只记 Warning，令牌照常返回
        Assert.Equal("access", vo.AccessToken);
        Assert.Equal("refresh", vo.RefreshToken);
    }
}
