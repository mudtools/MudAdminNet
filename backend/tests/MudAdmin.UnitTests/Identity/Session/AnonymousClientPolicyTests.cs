using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Auth;
using MudAdmin.Persistence.FreeSql.ReadModels.Auth;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Identity.Session;

public sealed class AnonymousClientPolicyTests
{
    private const string ClientId = "mud-admin-2026";
    private static readonly string[] PasswordSmsGrantTypes = ["password", "sms"];

    [Theory]
    [InlineData("192.168.1.10", "/auth/entry/config", new[] { "/auth/entry/config" }, new[] { "10.0.0.0/8" })]
    [InlineData("10.0.0.10", "/system/user/getInfo", new[] { "/auth/**" }, new string[0])]
    public async Task 启用客户端的入口配置应执行IP和路径策略(string ip, string path,
        string[] accessPaths, string[] ipWhitelist)
    {
        var policies = Policies(new ClientPolicy(ClientId, true, accessPaths, ipWhitelist));
        var clientInfo = ClientInfo(ip, path);
        var handler = new GetEntryConfigQueryHandler(policies,
            Options.Create(new AuthOptions()), clientInfo);

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetEntryConfigQuery(ClientId), CancellationToken.None));

        Assert.Equal(ErrorCodes.ClientDisabled, error.ErrorCode);
    }

    [Fact]
    public async Task 合法入口配置应返回展示和登录策略()
    {
        var policies = Policies(new ClientPolicy(ClientId, true, ["/auth/**"], ["10.0.0.0/8"])
        {
            Name = BrandingConstants.AdminAppName,
            Domain = "admin",
            GrantTypes = ["password", "sms"],
            DeviceType = "pc",
            MinClientVersion = "1.2.0",
            ActiveTimeout = 1800,
            Timeout = 28800
        });
        var handler = new GetEntryConfigQueryHandler(policies,
            Options.Create(new AuthOptions { CaptchaEnabled = true }),
            ClientInfo("10.0.0.10", "/auth/entry/config"));

        var result = await handler.Handle(new GetEntryConfigQuery($" {ClientId} "), CancellationToken.None);

        Assert.True(result.Enabled);
        Assert.Equal(ClientId, result.ClientId);
        Assert.Equal(BrandingConstants.AdminAppName, result.Name);
        Assert.Equal("admin", result.Domain);
        Assert.Equal(PasswordSmsGrantTypes, result.GrantTypes);
        Assert.Equal("pc", result.DeviceType);
        Assert.True(result.CaptchaEnabled);
        Assert.Equal("1.2.0", result.MinClientVersion);
        Assert.Equal(1800, result.ActiveTimeout);
        Assert.Equal(28800, result.Timeout);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 停用或未知客户端应返回禁用入口配置(bool exists)
    {
        var policies = Policies(exists
            ? new ClientPolicy(ClientId, false, ["/auth/**"], ["10.0.0.0/8"])
            : null);
        var handler = new GetEntryConfigQueryHandler(policies,
            Options.Create(new AuthOptions()), ClientInfo("192.168.1.10", "/system/user/getInfo"));

        var result = await handler.Handle(new GetEntryConfigQuery(ClientId), CancellationToken.None);

        Assert.False(result.Enabled);
        Assert.Equal(ClientId, result.ClientId);
    }

    [Theory]
    [InlineData("192.168.1.10", "/auth/binding/gitee", new[] { "/auth/binding/**" }, new[] { "10.0.0.0/8" })]
    [InlineData("10.0.0.10", "/auth/login", new[] { "/auth/binding/**" }, new string[0])]
    public async Task 第三方绑定被策略拒绝时不得签发state或授权地址(string ip, string path,
        string[] accessPaths, string[] ipWhitelist)
    {
        var policies = Policies(new ClientPolicy(ClientId, true, accessPaths, ipWhitelist));
        var cache = Substitute.For<ICacheStore>();
        var socialProvider = Substitute.For<ISocialAuthProvider>();
        var clientInfo = ClientInfo(ip, path);
        clientInfo.ClientId.Returns(ClientId);
        var handler = new GetSocialBindingUrlQueryHandler(socialProvider, cache, policies, clientInfo);

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetSocialBindingUrlQuery("gitee"), CancellationToken.None));

        Assert.Equal(ErrorCodes.ClientDisabled, error.ErrorCode);
        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        socialProvider.DidNotReceive().GetAuthorizeUrl(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task 合法第三方绑定应缓存十分钟state并返回对应授权地址()
    {
        var policies = Policies(new ClientPolicy(ClientId, true, ["/auth/binding/**"], ["10.0.0.0/8"]));
        var cache = Substitute.For<ICacheStore>();
        var socialProvider = Substitute.For<ISocialAuthProvider>();
        // 未命中同步源时企业授权地址为空，处理器应回退内置平台目录
        socialProvider.GetEnterpriseAuthorizeUrlAsync("gitee", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((string?)null);
        socialProvider.GetAuthorizeUrl("gitee", Arg.Any<string>())
            .Returns(call => $"https://example.invalid/authorize?state={call.ArgAt<string>(1)}");
        var clientInfo = ClientInfo("10.0.0.10", "/auth/binding/gitee");
        clientInfo.ClientId.Returns(ClientId);
        var handler = new GetSocialBindingUrlQueryHandler(socialProvider, cache, policies, clientInfo);

        var result = await handler.Handle(new GetSocialBindingUrlQuery(" gitee "), CancellationToken.None);
        var state = result.Split("state=", StringSplitOptions.None)[1];

        Assert.Matches("^[0-9a-f]{32}$", state);
        await cache.Received(1).SetAsync(CacheConstants.SocialStateKey + state, "gitee",
            TimeSpan.FromMinutes(10), CancellationToken.None);
        socialProvider.Received(1).GetAuthorizeUrl("gitee", state);
    }

    private static IClientPolicyReader Policies(ClientPolicy? policy)
    {
        var reader = Substitute.For<IClientPolicyReader>();
        reader.GetAsync(ClientId, Arg.Any<CancellationToken>()).Returns(policy);
        return reader;
    }

    private static IClientInfo ClientInfo(string ip, string path)
    {
        var info = Substitute.For<IClientInfo>();
        info.Ip.Returns(ip);
        info.RequestPath.Returns(path);
        return info;
    }
}
