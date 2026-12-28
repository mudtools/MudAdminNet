using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.Auth;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Identity.Authentication;

/// <summary>注册命令日志事件测试（同族）：成功/验证码失败/重名各恰好一条登录日志。</summary>
public class RegisterLoginInfoTests
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly ISysUserRepository _users = Substitute.For<ISysUserRepository>();
    private readonly ISysConfigRepository _configs = Substitute.For<ISysConfigRepository>();
    private readonly IPasswordVerifier _verifier = Substitute.For<IPasswordVerifier>();
    private readonly MemoryCacheStore _cache = new();
    private readonly IClientInfo _clientInfo = Substitute.For<IClientInfo>();

    private RegisterCommandHandler Handler(bool captchaEnabled = false, ClientPolicy? policy = null, string? clientId = null)
    {
        _verifier.Hash(Arg.Any<string>()).Returns("hash");
        var resolvedClientId = clientId ?? "mud-admin-2026";
        _clientInfo.ClientId.Returns(resolvedClientId);
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync(resolvedClientId, Arg.Any<CancellationToken>())
            .Returns(policy ?? new ClientPolicy(resolvedClientId, true, ["/**"], []));
        return new RegisterCommandHandler(_users, _configs, _verifier, _cache, _mediator, _clientInfo, policies,
            Options.Create(new AuthOptions { CaptchaEnabled = captchaEnabled }),
            NullLogger<RegisterCommandHandler>.Instance, TimeProvider.System);
    }

    [Theory]
    [InlineData("10.0.0.2", "/auth/register")]
    [InlineData("10.0.0.1", "/auth/login")]
    public async Task 注册请求必须通过客户端IP与路径策略(string ip, string path)
    {
        _clientInfo.Ip.Returns(ip);
        _clientInfo.RequestPath.Returns(path);
        var policy = new ClientPolicy("mud-admin-2026", true, ["/auth/register"], ["10.0.0.1"]);

        await Assert.ThrowsAsync<ServiceException>(() => Handler(policy: policy)
            .Handle(new RegisterCommand(Body()), CancellationToken.None).AsTask());

        await _users.DidNotReceive().AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    /// <summary>注册开关（sys.account.registerUser）：与验证码开关相互独立的两条闸门</summary>
    [Fact]
    public async Task 注册开关为false时应拒绝注册()
    {
        _configs.GetByKeyAsync(RegisterCommandHandler.RegisterUserConfigKey, Arg.Any<CancellationToken>())
            .Returns(SysConfig.Create("账号自助-是否开启用户注册功能", RegisterCommandHandler.RegisterUserConfigKey,
                "false", "Y", null));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await Handler().Handle(new RegisterCommand(Body()), CancellationToken.None));

        Assert.Contains("未开放注册", ex.Message);
        await _users.DidNotReceive().AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    /// <summary>注册开关缺失（未安装/未初始化）时保持开放，避免升级后意外锁死注册入口</summary>
    [Fact]
    public async Task 注册开关缺失时应放行()
    {
        await Handler().Handle(new RegisterCommand(Body()), CancellationToken.None);

        await _users.Received(1).AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    private static RegisterBody Body(string? code = null, string? uuid = null)
        => new() { Username = "newuser", Password = "p@ss123", UserType = "sys_user", Code = code, Uuid = uuid };

    [Fact]
    public async Task 注册成功应只发布一条成功日志()
    {
        await Handler().Handle(new RegisterCommand(Body()), CancellationToken.None);

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == "newuser" && e.Status == "0" && e.Msg == "注册成功"
                                        && e.ClientKey == "mud-admin-2026" && e.DeviceType == "pc"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 注册日志来源应取已校验客户端策略而非默认配置()
    {
        var policy = new ClientPolicy("mud-biz-2026", true, ["/**"], []) { DeviceType = "app" };

        await Handler(policy: policy, clientId: "mud-biz-2026")
            .Handle(new RegisterCommand(Body()), CancellationToken.None);

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.Status == "0" && e.ClientKey == "mud-biz-2026"
                                        && e.DeviceType == "app"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 注册验证码失败应只发布一条失败日志且来源取策略()
    {
        var policy = new ClientPolicy("mud-app-2026", true, ["/**"], []) { DeviceType = "app" };

        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await Handler(captchaEnabled: true, policy: policy, clientId: "mud-app-2026")
                .Handle(new RegisterCommand(Body("1", "u")), CancellationToken.None));

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == "newuser" && e.Status == "1"
                                        && e.Msg == "验证码已失效" && e.ClientKey == "mud-app-2026"
                                        && e.DeviceType == "app"),
            Arg.Any<CancellationToken>());
        await _users.DidNotReceive().AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 注册重名应只发布一条失败日志()
    {
        _users.ExistsByUserNameAsync("newuser", Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(true);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await Handler().Handle(new RegisterCommand(Body()), CancellationToken.None));

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == "newuser" && e.Status == "1"),
            Arg.Any<CancellationToken>());
    }
}
