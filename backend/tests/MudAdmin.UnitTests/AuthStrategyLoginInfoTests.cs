using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.Auth;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// 登录策略日志事件测试（observability-remediation-plan L1/L2/L3，Sqlite 临时库 + 内存缓存 + 真实 TokenService）：
/// 五策略成功/失败各恰好发布一条 LoginInfoEvent（验证码失败只在外层 catch 发布一次，标识用提交值），
/// Social/Xcx 成功日志用户名取装配结果、失败 Msg 携带平台名，事件时间取注入时钟，
/// 日志发布异常不影响登录结果。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AuthStrategyLoginInfoTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_login_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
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
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysUser>();
        _fsql.CodeFirst.SyncStructure<SysSocial>();
        _fsql.Insert(new SysUser
        {
            UserId = 100, UserName = "tester", NickName = "测试员", Password = "hash", Status = "0",
            Email = "t@example.com", PhoneNumber = "13800138000"
        }).ExecuteAffrows();
        _fsql.Insert(new List<SysSocial>
        {
            new() { Id = 1, UserId = 100, AuthId = "giteeu1", Source = "gitee", UserName = "tester" },
            new() { Id = 2, UserId = 100, AuthId = "xcxo1", Source = "xcx", OpenId = "o1", UserName = "tester" }
        }).ExecuteAffrows();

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
        _builder.BuildAsync(Arg.Any<SysUser>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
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

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private PasswordAuthStrategy Password() => new(_fsql, _builder, _issuer, _cache, _mediator, _clientInfo,
        _verifier, NullLogger<PasswordAuthStrategy>.Instance, _authOptions, _clock,
        Substitute.For<ISysConfigRepository>(), new PasswordLockPolicy(_cache));

    private EmailAuthStrategy Email() => new(_fsql, _builder, _issuer, _cache, _mediator, _clientInfo,
        _authOptions, NullLogger<EmailAuthStrategy>.Instance, _clock);

    private SmsAuthStrategy Sms() => new(_fsql, _builder, _issuer, _cache, _mediator, _clientInfo,
        _authOptions, NullLogger<SmsAuthStrategy>.Instance, _clock);

    private SocialAuthStrategy Social() => new(_socialProvider, _fsql, _builder, _issuer, _mediator, _clientInfo,
        _authOptions, NullLogger<SocialAuthStrategy>.Instance, _clock);

    private XcxAuthStrategy Xcx() => new(_socialProvider, _fsql, _builder, _issuer, _mediator, _clientInfo,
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
        var strategy = new PasswordAuthStrategy(_fsql, _builder, _issuer, _cache, _mediator, _clientInfo,
            _verifier, NullLogger<PasswordAuthStrategy>.Instance, options, _clock,
            Substitute.For<ISysConfigRepository>(), new PasswordLockPolicy(_cache));

        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await strategy.LoginAsync(new LoginBody { Username = "tester", Password = "p", Code = "1", Uuid = "u" }));

        await AssertSingleEventAsync("tester", "1", "验证码错误或已失效");
    }

    [Fact]
    public async Task 邮箱登录成功应只发布一条成功日志()
    {
        await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "t@example.com", "1234", TimeSpan.FromMinutes(5));

        await Email().LoginAsync(new LoginBody { Email = "t@example.com", EmailCode = "1234" });

        await AssertSingleEventAsync("t@example.com", "0", "登录成功");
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
    public async Task 短信登录成功应只发布一条成功日志()
    {
        await _cache.SetAsync(CacheConstants.CaptchaCodeKey + "13800138000", "1234", TimeSpan.FromMinutes(5));

        await Sms().LoginAsync(new LoginBody { PhoneNumber = "13800138000", SmsCode = "1234" });

        await AssertSingleEventAsync("13800138000", "0", "登录成功");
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

        // L2：成功日志用户名取装配结果，而非平台名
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
        // L2：成功日志用户名取装配结果，而非 appid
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

    // —— 登录欢迎票据（docs/login-welcome-push-plan.md ADR-3）：单漏斗覆盖五种登录方式 ——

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

/// <summary>注册命令日志事件测试（L1 同族）：成功/验证码失败/重名各恰好一条登录日志。</summary>
public class RegisterLoginInfoTests
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly ISysUserRepository _users = Substitute.For<ISysUserRepository>();
    private readonly ISysConfigRepository _configs = Substitute.For<ISysConfigRepository>();
    private readonly IPasswordVerifier _verifier = Substitute.For<IPasswordVerifier>();
    private readonly MemoryCacheStore _cache = new();
    private readonly IClientInfo _clientInfo = Substitute.For<IClientInfo>();

    private RegisterCommandHandler Handler(bool captchaEnabled = false, ClientPolicy? policy = null)
    {
        _verifier.Hash(Arg.Any<string>()).Returns("hash");
        _clientInfo.ClientId.Returns("mud-admin-2026");
        var policies = Substitute.For<IClientPolicyReader>();
        policies.GetAsync("mud-admin-2026", Arg.Any<CancellationToken>())
            .Returns(policy ?? new ClientPolicy("mud-admin-2026", true, ["/**"], []));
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
    public async Task 注册成功应只发布一条注册日志()
    {
        await Handler().Handle(new RegisterCommand(Body()), CancellationToken.None);

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == "newuser" && e.Status == "3" && e.Msg == "注册成功"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 注册验证码失败应只发布一条失败日志()
    {
        await Assert.ThrowsAsync<CaptchaException>(async () =>
            await Handler(captchaEnabled: true).Handle(new RegisterCommand(Body("1", "u")), CancellationToken.None));

        await _mediator.Received(1).Publish(
            Arg.Is<LoginInfoEvent>(e => e.UserName == "newuser" && e.Status == "1" && e.Msg == "验证码已失效"),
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