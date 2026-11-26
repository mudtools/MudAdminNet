using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests;

/// <summary>
/// 登录欢迎票据（docs/login-welcome-push-plan.md ADR-1/ADR-3）：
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

    private static (LoginTokenIssuer Issuer, ICacheStore Cache) Build(ICacheStore? cache = null)
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(), Arg.Any<long>(),
            Arg.Any<CancellationToken>()).Returns("access");
        tokens.CreateRefreshToken().Returns("refresh");

        var store = cache ?? Substitute.For<ICacheStore>();
        var issuer = new LoginTokenIssuer(tokens, TimeProvider.System, store, PolicyReader(),
            NullLogger<LoginTokenIssuer>.Instance);
        return (issuer, store);
    }

    private static LoginUser User(long? userId = 100)
        => new() { UserId = userId, UserType = "sys_user", Username = "tester" };

    [Fact]
    public async Task 登录签发应写入带TTL的一次性票据()
    {
        var (issuer, cache) = Build();

        await issuer.IssueAsync(User(), "c1", null, null);

        await cache.Received(1).SetAsync(
            CacheConstants.WelcomeTicketKey + "100",
            "1",
            TimeSpan.FromSeconds(120),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 用户标识缺失时不得写入票据()
    {
        var (issuer, cache) = Build();

        await issuer.IssueAsync(User(userId: null), "c1", null, null);

        await cache.DidNotReceive().SetAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 票据写入失败不得影响登录结果()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.When(c => c.SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>()))
            .Do(_ => throw new InvalidOperationException("缓存不可用"));
        var (issuer, _) = Build(cache);

        var vo = await issuer.IssueAsync(User(), "c1", null, null);

        // 推送是旁路能力：缓存抖动只记 Warning，令牌照常返回
        Assert.Equal("access", vo.AccessToken);
        Assert.Equal("refresh", vo.RefreshToken);
    }
}
