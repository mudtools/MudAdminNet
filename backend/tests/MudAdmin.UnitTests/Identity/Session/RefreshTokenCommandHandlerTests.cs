using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Auth;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 刷新令牌用例测试（docs/需求说明-02-组织机构权限架构.md）：
/// 单次兑换、轮换使旧会话失效、会话过期按 UserId 重建、停用/删除用户拒绝。
/// </summary>
public class RefreshTokenCommandHandlerTests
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

    private static (RefreshTokenCommandHandler Handler, ITokenService Tokens, IUserSessionManager Sessions) Build(
        IClientPolicyReader? policies = null, IClientInfo? clientInfo = null)
    {
        var tokens = Substitute.For<ITokenService>();
        var sessions = Substitute.For<IUserSessionManager>();
        clientInfo ??= Substitute.For<IClientInfo>();
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(), Arg.Any<long>(),
            Arg.Any<CancellationToken>()).Returns("new-access");
        tokens.CreateRefreshToken().Returns("new-refresh");
        return (new RefreshTokenCommandHandler(tokens, sessions, policies ?? PolicyReader(), clientInfo),
            tokens, sessions);
    }

    private static LoginUser User() => new() { UserId = 100, UserType = "sys_user", Username = "tester" };

    [Fact]
    public async Task 空刷新令牌应拒绝()
    {
        var (handler, _, _) = Build();

        var ex = await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(new RefreshTokenCommand(null), CancellationToken.None));

        Assert.Equal("刷新令牌不能为空", ex.Message);
    }

    [Fact]
    public async Task 无效或已使用的刷新令牌应拒绝()
    {
        var (handler, tokens, _) = Build();
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns((RefreshTokenInfo?)null);

        var ex = await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(new RefreshTokenCommand("r1"), CancellationToken.None));

        Assert.Equal("刷新令牌无效或已使用", ex.Message);
    }

    [Theory]
    [InlineData("192.168.1.10", "/auth/refresh", new[] { "/auth/refresh" }, new[] { "10.0.0.0/8" })]
    [InlineData("10.0.0.10", "/system/user/getInfo", new[] { "/auth/**" }, new string[0])]
    public async Task 刷新令牌应执行客户端IP和路径策略(string ip, string path,
        string[] accessPaths, string[] ipWhitelist)
    {
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync("c1", Arg.Any<CancellationToken>()).Returns(
            new ClientPolicy("c1", true, accessPaths, ipWhitelist)
            {
                GrantTypes = ["password"],
                DeviceType = "pc",
                ActiveTimeout = 1800,
                Timeout = 86400
            });
        var clientInfo = Substitute.For<IClientInfo>();
        clientInfo.Ip.Returns(ip);
        clientInfo.RequestPath.Returns(path);
        var (handler, tokens, _) = Build(policies, clientInfo);
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenInfo(100, "old-access", "c1"));

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new RefreshTokenCommand("r1"), CancellationToken.None));

        Assert.Equal(ErrorCodes.ClientDisabled, error.ErrorCode);
        await tokens.DidNotReceive().CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 会话仍在应轮换并使旧会话失效()
    {
        var (handler, tokens, sessions) = Build();
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenInfo(100, "old-access", "c1"));
        tokens.LoadSessionAsync("old-access", Arg.Any<CancellationToken>()).Returns(User());

        var vo = await handler.Handle(new RefreshTokenCommand("r1"), CancellationToken.None);

        Assert.Equal("new-access", vo.AccessToken);
        Assert.Equal("new-refresh", vo.RefreshToken);
        await tokens.Received(1).RemoveSessionAsync("old-access", Arg.Any<CancellationToken>());
        await tokens.Received(1).SaveSessionAsync("new-access",
            Arg.Is<LoginUser>(u => u.Token == "new-access" && u.RefreshToken == "new-refresh"),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await tokens.Received(1).StoreRefreshTokenAsync("new-refresh",
            Arg.Is<RefreshTokenInfo>(i => i.UserId == 100 && i.AccessToken == "new-access" && i.ClientId == "c1"),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RebuildAsync(Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 创建访问令牌前应写入刷新记录中的客户端与设备字段()
    {
        var (handler, tokens, _) = Build();
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenInfo(100, "old-access", "c1", "admin", "device-1", "1.0.0"));
        var stale = User();
        stale.ClientId = "stale-client";
        stale.ClientKey = "stale-client";
        stale.DeviceType = "app";
        stale.DeviceId = "stale-device";
        stale.ClientVersion = "0.1.0";
        tokens.LoadSessionAsync("old-access", Arg.Any<CancellationToken>()).Returns(stale);

        LoginUser? snapshot = null;
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), "c1", Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var user = call.Arg<LoginUser>();
                snapshot = new LoginUser
                {
                    ClientId = user.ClientId,
                    ClientKey = user.ClientKey,
                    DeviceType = user.DeviceType,
                    DeviceId = user.DeviceId,
                    ClientVersion = user.ClientVersion
                };
                return Task.FromResult("new-access");
            });

        await handler.Handle(new RefreshTokenCommand("r1", "1.1.0"), CancellationToken.None);

        Assert.NotNull(snapshot);
        Assert.Equal("c1", snapshot.ClientId);
        Assert.Equal("c1", snapshot.ClientKey);
        Assert.Equal("pc", snapshot.DeviceType);
        Assert.Equal("device-1", snapshot.DeviceId);
        Assert.Equal("1.1.0", snapshot.ClientVersion);
    }

    [Fact]
    public async Task 会话过期应重建新鲜快照()
    {
        var (handler, tokens, sessions) = Build();
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenInfo(100, "old-access", "c1"));
        tokens.LoadSessionAsync("old-access", Arg.Any<CancellationToken>()).Returns((LoginUser?)null);
        sessions.RebuildAsync(100, "c1", Arg.Any<CancellationToken>()).Returns(User());

        var vo = await handler.Handle(new RefreshTokenCommand("r1"), CancellationToken.None);

        Assert.Equal("new-access", vo.AccessToken);
        await sessions.Received(1).RebuildAsync(100, "c1", Arg.Any<CancellationToken>());
        await tokens.Received(1).SaveSessionAsync("new-access", Arg.Any<LoginUser>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 用户不存在或停用时重建失败应拒绝()
    {
        var (handler, tokens, sessions) = Build();
        tokens.RedeemRefreshTokenAsync("r1", Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenInfo(100, "old-access", "c1"));
        tokens.LoadSessionAsync("old-access", Arg.Any<CancellationToken>()).Returns((LoginUser?)null);
        sessions.RebuildAsync(100, "c1", Arg.Any<CancellationToken>()).Returns((LoginUser?)null);

        var ex = await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(new RefreshTokenCommand("r1"), CancellationToken.None));

        Assert.Equal("登录已过期，请重新登录", ex.Message);
        await tokens.DidNotReceive().SaveSessionAsync(Arg.Any<string>(), Arg.Any<LoginUser>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// 护栏（docs/需求说明-01-系统基础设施.md）：刷新令牌不得接入登录签发漏斗 ——
    /// 漏斗负责写登录欢迎票据，一旦刷新也走漏斗，每次令牌轮换都会重复推送欢迎消息。
    /// 本 Handler 只依赖令牌/会话端口，构造参数中出现 <see cref="ICacheStore"/> 或
    /// <see cref="LoginTokenIssuer"/> 即视为违规。
    /// </summary>
    [Fact]
    public void 刷新令牌处理器不得接入登录签发漏斗()
    {
        var parameterTypes = typeof(RefreshTokenCommandHandler)
            .GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .ToList();

        Assert.DoesNotContain(typeof(ICacheStore), parameterTypes);
        Assert.DoesNotContain(typeof(LoginTokenIssuer), parameterTypes);
    }
}