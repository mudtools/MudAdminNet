using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Auth;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Identity.Authentication;

public class EntryTicketTests
{
    private const string ClientId = "mud-biz-2026";
    private const string DeviceId = "pc-device-1";

    private static (ExchangeEntryTicketCommandHandler Handler, ICacheStore Cache,
        ITokenService Tokens, IUserSessionManager Sessions, IEntryAccessReader Access) Build(
            EntryTicketPayload? payload, IClientPolicyReader? policies = null, IClientInfo? clientInfo = null)
    {
        var cache = Substitute.For<ICacheStore>();
        cache.TakeAsync<EntryTicketPayload>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(payload);

        if (policies is null)
        {
            policies = Substitute.For<IClientPolicyReader>();
            policies.GetAsync(ClientId, Arg.Any<CancellationToken>()).Returns(
                new ClientPolicy(ClientId, true, [], [])
                {
                    Domain = "biz",
                    GrantTypes = ["password"],
                    DeviceType = "pc",
                    ActiveTimeout = 7200,
                    Timeout = 604800
                });
        }
        clientInfo ??= Substitute.For<IClientInfo>();

        var access = Substitute.For<IEntryAccessReader>();
        access.CanEnterAsync(100, false, "biz", "pc", Arg.Any<CancellationToken>()).Returns(true);

        var sessions = Substitute.For<IUserSessionManager>();
        sessions.RebuildAsync(100, ClientId, Arg.Any<CancellationToken>()).Returns(
            new LoginUser { UserId = 100, UserType = "sys_user", Username = "tester" });

        var tokens = Substitute.For<ITokenService>();
        tokens.CreateAccessTokenAsync(Arg.Any<LoginUser>(), ClientId, Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns("biz-access");
        tokens.CreateRefreshToken().Returns("biz-refresh");

        var issuer = new LoginTokenIssuer(tokens, TimeProvider.System, cache, policies,
            NullLogger<LoginTokenIssuer>.Instance);
        var handler = new ExchangeEntryTicketCommandHandler(policies, access, sessions, issuer, cache, clientInfo);
        return (handler, cache, tokens, sessions, access);
    }

    private static EntryTicketPayload Payload() => new(100, ClientId, "biz", DeviceId, "entry");

    private static ExchangeEntryTicketCommand Command(string? deviceId = DeviceId) => new(new()
    {
        Ticket = "ticket-1",
        TargetClientId = ClientId,
        DeviceId = deviceId,
        ClientVersion = "1.0.0"
    });

    [Fact]
    public async Task 设备匹配时应签发目标端会话()
    {
        var (handler, _, tokens, _, _) = Build(Payload());

        var result = await handler.Handle(Command(), CancellationToken.None);

        Assert.Equal("biz-access", result.AccessToken);
        Assert.Equal(ClientId, result.ClientId);
        await tokens.Received(1).CreateAccessTokenAsync(
            Arg.Is<LoginUser>(user => user.ClientId == ClientId && user.DeviceId == DeviceId),
            ClientId,
            7200,
            Arg.Any<CancellationToken>());
        await tokens.DidNotReceive().ClearDeviceRevocationAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 兑换成功应写入目标端欢迎票据()
    {
        var (handler, cache, _, _, _) = Build(Payload());

        await handler.Handle(Command(), CancellationToken.None);

        // 入口兑换也是"进入目标端"：按目标 clientId 签发一次性票据，业务端建连即可收到欢迎消息
        await cache.Received(1).SetAsync(CacheConstants.WelcomeTicket(ClientId, 100), "1",
            TimeSpan.FromSeconds(120), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已撤销设备不得通过入口兑换重新开放()
    {
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync(ClientId, Arg.Any<CancellationToken>()).Returns(
            new ClientPolicy(ClientId, true, [], [])
            {
                Domain = "biz",
                GrantTypes = ["password"],
                DeviceType = "pc",
                ActiveTimeout = 7200,
                Timeout = 604800
            });
        var (handler, _, tokens, sessions, _) = Build(Payload(), policies);
        tokens.IsDeviceRevokedAsync(100, DeviceId, Arg.Any<CancellationToken>()).Returns(true);

        var error = await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(Command(), CancellationToken.None));

        Assert.Equal("当前设备已被撤销，请重新登录", error.Message);
        await tokens.DidNotReceive().CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<CancellationToken>());
        await tokens.DidNotReceive().SaveSessionAsync(Arg.Any<string>(), Arg.Any<LoginUser>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await tokens.DidNotReceive().ClearDeviceRevocationAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await sessions.Received(1).RebuildAsync(100, ClientId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 匿名兑换应按重建后的目标身份判断超管权限()
    {
        var (handler, _, _, sessions, access) = Build(Payload());
        sessions.RebuildAsync(100, ClientId, Arg.Any<CancellationToken>()).Returns(
            new LoginUser
            {
                UserId = 100,
                UserType = "sys_user",
                Username = "admin",
                RolePermission = new HashSet<string> { PermissionConstants.AllPermission }
            });
        access.CanEnterAsync(100, true, "biz", "pc", Arg.Any<CancellationToken>()).Returns(true);

        var result = await handler.Handle(Command(), CancellationToken.None);

        Assert.Equal("biz-access", result.AccessToken);
        await access.Received(1).CanEnterAsync(100, true, "biz", "pc", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pc-other-device")]
    public async Task 设备缺失或不匹配时应拒绝且不得重建会话(string? deviceId)
    {
        var (handler, _, tokens, sessions, _) = Build(Payload());

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(Command(deviceId), CancellationToken.None));

        Assert.Equal(ErrorCodes.EntryForbidden, error.ErrorCode);
        await sessions.DidNotReceive().RebuildAsync(Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await tokens.DidNotReceive().CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("192.168.1.10", "/auth/entry/exchange", new[] { "/auth/entry/exchange" }, new[] { "10.0.0.0/8" })]
    [InlineData("10.0.0.10", "/system/user/getInfo", new[] { "/auth/**" }, new string[0])]
    public async Task 匿名兑换应执行客户端IP和路径策略(string ip, string path,
        string[] accessPaths, string[] ipWhitelist)
    {
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync(ClientId, Arg.Any<CancellationToken>()).Returns(
            new ClientPolicy(ClientId, true, accessPaths, ipWhitelist)
            {
                Domain = "biz",
                GrantTypes = ["password"],
                DeviceType = "pc",
                ActiveTimeout = 7200,
                Timeout = 604800
            });
        var clientInfo = Substitute.For<IClientInfo>();
        clientInfo.Ip.Returns(ip);
        clientInfo.RequestPath.Returns(path);
        var (handler, _, tokens, sessions, _) = Build(Payload(), policies, clientInfo);

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(Command(), CancellationToken.None));

        Assert.Equal(ErrorCodes.ClientDisabled, error.ErrorCode);
        await sessions.DidNotReceive().RebuildAsync(Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await tokens.DidNotReceive().CreateAccessTokenAsync(Arg.Any<LoginUser>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 票据缺失或已消费时应拒绝()
    {
        var (handler, _, _, sessions, _) = Build(null);

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(Command(), CancellationToken.None));

        Assert.Equal(ErrorCodes.EntryForbidden, error.ErrorCode);
        await sessions.DidNotReceive().RebuildAsync(Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }
}