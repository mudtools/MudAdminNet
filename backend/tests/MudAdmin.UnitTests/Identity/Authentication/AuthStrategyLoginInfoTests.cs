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

/// <summary>
/// 登录策略日志事件测试（docs/需求说明-01-系统基础设施.md Sqlite 临时库 + 内存缓存 + 真实 TokenService）：
/// 五策略成功/失败各恰好发布一条 LoginInfoEvent（验证码失败只在外层 catch 发布一次，标识用提交值），
/// 成功日志用户名统一取装配结果（短信/邮箱/社交/小程序均记真实账号，失败保留提交标识），事件时间取注入时钟，
/// 日志发布异常不影响登录结果。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AuthStrategyLoginInfoTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private readonly ILoginUserStore _loginUsers = Substitute.For<ILoginUserStore>();
    private readonly MemoryCacheStore _cache = new();
    private readonly TokenService _tokens;
    private readonly IOptions<AuthOptions> _authOptions = Options.Create(new AuthOptions { CaptchaEnabled = false });
    private readonly LoginTokenIssuer _issuer;
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly ILoginUserBuilder _builder = Substitute.For<ILoginUserBuilder>();
    private readonly IPasswordVerifier _verifier = Substitute.For<IPasswordVerifier>();
    private readonly ISocialAuthProvider _socialProvider = Substitute.For<ISocialAuthProvider>();
    private readonly IClientInfo _clientInfo = Substitute.For<IClientInfo>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

    public AuthStrategyLoginInfoTests()
    {
        SnowflakeId.Initialize();

        // 登录数据经 Contracts 端口读取：策略测试只关心流程与日志语义，数据面用替身
        var account = new LoginAccount(100, "tester", "测试员", null, "sys_user", "hash", "0");
        _loginUsers.FindByUserNameAsync("tester", Arg.Any<CancellationToken>()).Returns(account);
        _loginUsers.FindByPhoneNumberAsync("13800138000", Arg.Any<CancellationToken>()).Returns(account);
        _loginUsers.FindByEmailAsync("t@example.com", Arg.Any<CancellationToken>()).Returns(account);
        // 未命中（未绑定）时返回明确的"未绑定"结果，避免非空返回类型在替身上退化为 null
        _loginUsers.FindBySocialAuthIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new LoginSocialBinding(false, null));
        _loginUsers.FindBySocialOpenIdAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new LoginSocialBinding(false, null));
        _loginUsers.FindBySocialAuthIdAsync("giteeu1", Arg.Any<CancellationToken>())
            .Returns(new LoginSocialBinding(true, account));
        _loginUsers.FindBySocialOpenIdAsync("o1", "xcx", Arg.Any<CancellationToken>())
            .Returns(new LoginSocialBinding(true, account));

        // HS256 要求密钥 ≥256 位，默认占位密钥不足，测试用 64 字符哑密钥
        _tokens = new TokenService(Options.Create(new JwtOptions { IssuerSigningKey = new string('k', 64) }), _cache);
        _clock.GetUtcNow().Returns(FixedNow);
        var policyReader = Substitute.For<IClientPolicyReader>();
        policyReader.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ClientPolicy("mud-admin-2026", true, [], [])
            {
                GrantTypes = ["password", "sms", "email", "social", "xcx"],
                DeviceType = "pc",
                ActiveTimeout = 1800,
                Timeout = 28800
            });
        _issuer = new LoginTokenIssuer(_tokens, _clock, _cache, policyReader,
            NullLogger<LoginTokenIssuer>.Instance);
        _builder.BuildAsync(Arg.Any<LoginAccount>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new LoginUser { UserId = 100, UserType = "sys_user", Username = "tester", MenuPermission = new HashSet<string>() });
        _verifier.Verify(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        _clientInfo.ClientId.Returns("mud-admin-2026");
        _clientInfo.Ip.Returns("127.0.0.1");
        _clientInfo.Browser.Returns("Chrome");
        _clientInfo.Os.Returns("Windows");
        _socialProvider.AuthenticateAsync("gitee", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SocialAuthUser { Source = "gitee", Uuid = "u1" });
        _socialProvider.AuthenticateWechatMiniProgramAsync("wx123", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SocialAuthUser { Source = "xcx", Uuid = "o1", OpenId = "o1" });
    }

    private PasswordAuthStrategy Password() => new(_loginUsers, _builder, _issuer, _cache, _mediator, _clientInfo,
        _verifier, NullLogger<PasswordAuthStrategy>.Instance, _authOptions, _clock,
        Substitute.For<ISysConfigRepository>(), new PasswordLockPolicy(_cache));

    private EmailAuthStrategy Email() => new(_loginUsers, _builder, _issuer, _cache, _mediator, _clientInfo,
        _authOptions, NullLogger<EmailAuthStrategy>.Instance, _clock);

    private SmsAuthStrategy Sms() => new(_loginUsers, _builder, _issuer, _cache, _mediator, _clientInfo,
        _authOptions, NullLogger<SmsAuthStrategy>.Instance, _clock);

    private SocialAuthStrategy Social() => new(_socialProvider, _loginUsers, _builder, _issuer, _mediator, _clientInfo,
        _authOptions, NullLogger<SocialAuthStrategy>.Instance, _clock);

    private XcxAuthStrategy Xcx() => new(_socialProvider, _loginUsers, _builder, _issuer, _mediator, _clientInfo,
        _authOptions, NullLogger<XcxAuthStrategy>.Instance, _clock);

    private async Task AssertSingleEventAsync(string identifier, string status, string? msg = null)
        => await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == identifier && e.Status == status
                                        && (msg == null || e.Msg == msg)),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task 密码登录成功应只发布一条成功日志()
    {
        var vo = await Password().LoginAsync(new LoginBody { Username = "tester", Password = "p" });

        Assert.False(string.IsNullOrEmpty(vo.AccessToken));
        await AssertSingleEventAsync("tester", "0", "登录成功");
    }

    [Fact]
    public async Task 密码登录失败应只发布一条失败日志()
    {
        _verifier.Verify(Arg.Any<string>(), Arg.Any<string>()).Returns(false);

        await Assert.ThrowsAsync<UserException>(async () =>
            await Password().LoginAsync(new LoginBody { Username = "tester", Password = "bad" }));

        await AssertSingleEventAsync("tester", "1", "用户不存在/密码错误");
    }

    [Fact]
    public async Task 验证码失败应只发布一条失败日志且标识用提交值()
    {
        var options = Options.Create(new AuthOptions { CaptchaEnabled = true });
        var strategy = new PasswordAuthStrategy(_loginUsers, _builder, _issuer, _cache, _mediator, _clientInfo,
            _verifier, NullLogger<PasswordAuthStrategy>.Instance, options, _clock,
            Substitute.For<ISysConfigRepository>(), new PasswordLockPolicy(_cache));

        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await strategy.LoginAsync(new LoginBody { Username = "tester", Password = "p", Code = "1", Uuid = "u" }));

        await AssertSingleEventAsync("tester", "1", "验证码错误或已失效");
    }

    [Fact]
    public async Task 邮箱登录成功应只发布一条成功日志且记真实用户名()
    {
        await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "t@example.com", "1234", TimeSpan.FromMinutes(5));

        await Email().LoginAsync(new LoginBody { Email = "t@example.com", EmailCode = "1234" });

        // 提交标识与账号不同时仍记真实用户名（FR-5.9）
        await AssertSingleEventAsync("tester", "0", "登录成功");
    }

    [Fact]
    public async Task 邮箱验证码错误应只发布一条失败日志()
    {
        await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "t@example.com", "9999", TimeSpan.FromMinutes(5));

        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await Email().LoginAsync(new LoginBody { Email = "t@example.com", EmailCode = "1234" }));

        await AssertSingleEventAsync("t@example.com", "1", "验证码错误");
    }

    [Fact]
    public async Task 短信登录成功应只发布一条成功日志且记真实用户名()
    {
        await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "13800138000", "1234", TimeSpan.FromMinutes(5));

        await Sms().LoginAsync(new LoginBody { PhoneNumber = "13800138000", SmsCode = "1234" });

        // 提交标识与账号不同时仍记真实用户名（FR-5.9）
        await AssertSingleEventAsync("tester", "0", "登录成功");
    }

    [Fact]
    public async Task 短信验证码失效应只发布一条失败日志()
    {
        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await Sms().LoginAsync(new LoginBody { PhoneNumber = "13800138000", SmsCode = "1234" }));

        await AssertSingleEventAsync("13800138000", "1", "验证码已失效");
    }

    [Fact]
    public async Task 第三方登录成功应只发布一条成功日志()
    {
        await Social().LoginAsync(new LoginBody { Source = "gitee", SocialCode = "c", SocialState = "s" });

        // 成功日志用户名取装配结果，而非平台名
        await AssertSingleEventAsync("tester", "0", "登录成功");
    }

    [Fact]
    public async Task 第三方未绑定应只发布一条失败日志()
    {
        _socialProvider.AuthenticateAsync("gitee", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SocialAuthUser { Source = "gitee", Uuid = "unknown" });

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await Social().LoginAsync(new LoginBody { Source = "gitee", SocialCode = "c", SocialState = "s" }));

        await AssertSingleEventAsync("gitee", "1", "[gitee] 你还没有绑定第三方账号，绑定后才可以登录！");
    }

    [Fact]
    public async Task 小程序登录成功应只发布一条成功日志()
    {
        var vo = await Xcx().LoginAsync(new LoginBody { Appid = "wx123", XcxCode = "c" });

        Assert.Equal("o1", vo.Openid);
        // 成功日志用户名取装配结果，而非 appid
        await AssertSingleEventAsync("tester", "0", "登录成功");
    }

    [Fact]
    public async Task 小程序未绑定应只发布一条失败日志()
    {
        _socialProvider.AuthenticateWechatMiniProgramAsync("wx123", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SocialAuthUser { Source = "xcx", Uuid = "unknown", OpenId = "unknown" });

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await Xcx().LoginAsync(new LoginBody { Appid = "wx123", XcxCode = "c" }));

        await AssertSingleEventAsync("wx123", "1", "[xcx] 该小程序账号未绑定系统用户，请先完成系统用户绑定");
    }

    [Fact]
    public async Task 事件时间应取注入时钟()
    {
        await Password().LoginAsync(new LoginBody { Username = "tester", Password = "p" });

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.LoginTime == FixedNow.UtcDateTime),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 日志发布异常不应影响登录结果()
    {
        _mediator.When(m => m.Publish(Arg.Any<LoginInfoEvent>(), Arg.Any<CancellationToken>()).AsTask())
            .Do(_ => throw new InvalidOperationException("日志库不可用"));

        var vo = await Password().LoginAsync(new LoginBody { Username = "tester", Password = "p" });

        Assert.False(string.IsNullOrEmpty(vo.AccessToken));
    }

    // 登录欢迎票据（docs/需求说明-01-系统基础设施.md）：单漏斗覆盖五种登录方式

    [Theory]
    [InlineData("password")]
    [InlineData("email")]
    [InlineData("sms")]
    [InlineData("social")]
    [InlineData("xcx")]
    public async Task 各登录方式成功均应写入欢迎票据(string grantType)
    {
        await LoginAsync(grantType);

        Assert.Equal("1", await _cache.GetAsync<string>(CacheConstants.WelcomeTicket("mud-admin-2026", 100)));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("email")]
    [InlineData("sms")]
    [InlineData("social")]
    [InlineData("xcx")]
    public async Task 登录失败不得写入欢迎票据(string grantType)
    {
        await Assert.ThrowsAnyAsync<Exception>(() => LoginAsync(grantType, success: false));

        Assert.Null(await _cache.GetAsync<string>(CacheConstants.WelcomeTicket("mud-admin-2026", 100)));
    }

    /// <summary>按授权类型驱动一次真实登录（success=false 时制造失败前置条件，验证"失败不写票"）。</summary>
    private async Task LoginAsync(string grantType, bool success = true)
    {
        if (grantType == "email" && success)
        {
            await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "t@example.com", "1234", TimeSpan.FromMinutes(5));
        }
        if (grantType == "sms" && success)
        {
            await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "13800138000", "1234", TimeSpan.FromMinutes(5));
        }

        if (!success)
        {
            switch (grantType)
            {
                case "password":
                    _verifier.Verify(Arg.Any<string>(), Arg.Any<string>()).Returns(false);
                    break;
                case "social":
                    _socialProvider.AuthenticateAsync("gitee", Arg.Any<string>(), Arg.Any<string>(),
                            Arg.Any<CancellationToken>())
                        .Returns(new SocialAuthUser { Source = "gitee", Uuid = "unknown" });
                    break;
                case "xcx":
                    _socialProvider.AuthenticateWechatMiniProgramAsync("wx123", Arg.Any<string>(),
                            Arg.Any<CancellationToken>())
                        .Returns(new SocialAuthUser { Source = "xcx", Uuid = "unknown", OpenId = "unknown" });
                    break;
                // email / sms：不预置验证码缓存即必然失败
            }
        }

        switch (grantType)
        {
            case "password":
                await Password().LoginAsync(new LoginBody { Username = "tester", Password = "p" });
                break;
            case "email":
                await Email().LoginAsync(new LoginBody { Email = "t@example.com", EmailCode = "1234" });
                break;
            case "sms":
                await Sms().LoginAsync(new LoginBody { PhoneNumber = "13800138000", SmsCode = "1234" });
                break;
            case "social":
                await Social().LoginAsync(new LoginBody { Source = "gitee", SocialCode = "c", SocialState = "s" });
                break;
            case "xcx":
                await Xcx().LoginAsync(new LoginBody { Appid = "wx123", XcxCode = "c" });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(grantType), grantType, "未覆盖的授权类型");
        }
    }
}
