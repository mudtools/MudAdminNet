using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using MudAdmin.Api.Authentication;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests.Auth;

/// <summary>
/// 认证事件链回归（离线，直接驱动 JwtBearerEvents 委托）：
/// 核心不变量——JWT 校验与会话校验必须作用于同一凭证；
/// 提取顺序 Query → Header → Cookie，Cookie 通道可用。
/// </summary>
[Trait("Category", "Component")]
public class AuthenticationExtensionsTests
{
    private sealed class FakeTokenService : ITokenService
    {
        public Dictionary<string, LoginUser> Sessions { get; } = new();
        public string? LastLoadedToken { get; private set; }

        public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
        {
            LastLoadedToken = token;
            return Task.FromResult(Sessions.GetValueOrDefault(token));
        }

        public Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds, CancellationToken ct = default)
            => throw new NotSupportedException();
        public string CreateRefreshToken() => throw new NotSupportedException();
        public Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RemoveSessionAsync(string token, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RevokeAsync(string accessToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> IsDeviceRevokedAsync(long userId, string? deviceId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task ClearDeviceRevocationAsync(long userId, string deviceId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public string SessionKey(string token) => TokenConstants.LoginTokenPrefix + token;
    }

    private static readonly AuthenticationScheme Scheme =
        new(JwtBearerDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, typeof(JwtBearerHandler));

    /// <summary>测试用签名密钥（HS256 要求 ≥32 字节；生产由环境变量注入）</summary>
    private static IConfiguration Configuration()
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:IssuerSigningKey"] = new string('k', 64)
            })
            .Build();

    private static (JwtBearerOptions Options, FakeTokenService Tokens, DefaultHttpContext Http) CreatePipeline()
    {
        var configuration = Configuration();
        var services = new ServiceCollection();
        services.AddLogging();
        var tokens = new FakeTokenService();
        services.AddSingleton<ITokenService>(tokens);
        services.AddMudAdminAuthentication(configuration);
        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        var http = new DefaultHttpContext { RequestServices = provider };
        http.Response.Body = new MemoryStream();
        return (options, tokens, http);
    }

    private static JwtSecurityToken JwtWithClient(string clientId)
        => new(claims: [new Claim(TokenConstants.ClientIdClaim, clientId)]);

    /// <summary>会话读取必然失败（模拟安装期 Redis:Configuration 未配置）。</summary>
    private sealed class UnavailableCacheTokenService : ITokenService
    {
        public Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default)
            => throw new InvalidOperationException("尚未配置缓存连接（Redis:Configuration）");

        public Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds, CancellationToken ct = default)
            => throw new NotSupportedException();
        public string CreateRefreshToken() => throw new NotSupportedException();
        public Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task StoreRefreshTokenAsync(string refreshToken, RefreshTokenInfo info, TimeSpan expiry, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<RefreshTokenInfo?> RedeemRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RemoveSessionAsync(string token, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task RevokeAsync(string accessToken, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> IsDeviceRevokedAsync(long userId, string? deviceId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task ClearDeviceRevocationAsync(long userId, string deviceId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public string SessionKey(string token) => TokenConstants.LoginTokenPrefix + token;
    }

    private static (JwtBearerOptions Options, DefaultHttpContext Http) CreatePipelineWith(ITokenService tokenService)
    {
        var configuration = Configuration();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(tokenService);
        services.AddMudAdminAuthentication(configuration);
        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Response.Body = new MemoryStream();
        return (options, http);
    }

    /// <summary>.NET 10 JwtBearer 默认 JsonWebTokenHandler：SecurityToken 为 JsonWebToken 而非 JwtSecurityToken</summary>
    private static JsonWebToken JsonWebTokenWithClient(string clientId)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, string> { [TokenConstants.ClientIdClaim] = clientId });
        var encoded = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payload));
        return new JsonWebToken($"eyJhbGciOiJIUzI1NiJ9.{encoded}.c2ln");
    }

    private static LoginUser User(long id) => new() { UserId = id, Username = $"user{id}" };

    [Fact]
    public void ExtractToken应忽略Query且Header优先()
    {
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString($"?{TokenConstants.Authentication}=query-token");
        http.Request.Headers[TokenConstants.Authentication] = "Bearer header-token";

        Assert.Equal("header-token", AuthenticationExtensions.ExtractToken(http.Request));

        var queryOnly = new DefaultHttpContext();
        queryOnly.Request.QueryString = new QueryString($"?{TokenConstants.Authentication}=query-token");
        Assert.Null(AuthenticationExtensions.ExtractToken(queryOnly.Request));
    }

    [Fact]
    public void ExtractToken应Header优先Cookie兜底()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers[TokenConstants.Authentication] = "Bearer header-token";
        Assert.Equal("header-token", AuthenticationExtensions.ExtractToken(http.Request));

        var cookieOnly = new DefaultHttpContext();
        cookieOnly.Request.Headers.Cookie = $"{TokenConstants.Authentication}=cookie-token";
        Assert.Equal("cookie-token", AuthenticationExtensions.ExtractToken(cookieOnly.Request));
    }

    [Fact]
    public async Task Cookie令牌_会话校验应使用同一凭证且登录成功()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["cookie-token"] = User(7);
        http.Request.Headers.Cookie = $"{TokenConstants.Authentication}=cookie-token";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        Assert.Equal("cookie-token", received.Token);

        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };
        await options.Events.OnTokenValidated(validated);

        Assert.Null(validated.Result?.Failure);
        Assert.Equal("cookie-token", tokens.LastLoadedToken);
        // LoginUser 经 Items 交接给 CurrentUserScopeMiddleware（AsyncLocal 写入不在认证事件内）
        Assert.Equal(7, (http.Items[TokenConstants.LoginUserKey] as LoginUser)?.UserId);
    }

    [Fact]
    public async Task Query与Header携带不同令牌_会话校验应忽略Query跟随Header()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["query-token"] = User(1);
        tokens.Sessions["header-token"] = User(2);
        http.Request.QueryString = new QueryString($"?{TokenConstants.Authentication}=query-token");
        http.Request.Headers[TokenConstants.Authentication] = "Bearer header-token";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);

        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };
        await options.Events.OnTokenValidated(validated);

        // 令牌不进 URL：Query 来源一律忽略，会话校验只作用于 Authorization 头凭证
        Assert.Equal("header-token", tokens.LastLoadedToken);
        Assert.Equal(2, (http.Items[TokenConstants.LoginUserKey] as LoginUser)?.UserId);
    }

    [Theory]
    [InlineData("/install/status")]
    [InlineData("/install/database/test")]
    [InlineData("/install/execute")]
    public async Task 安装向导路径应跳过令牌提取(string path)
    {
        var (options, _, http) = CreatePipeline();
        http.Request.Path = path;
        http.Request.Headers[TokenConstants.Authentication] = "Bearer stale-token";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);

        // 安装期缓存/库未配置：残留 token 不得进入会话校验
        Assert.Null(received.Token);
        Assert.False(http.Items.ContainsKey(TokenConstants.Authentication));
    }

    [Fact]
    public async Task 会话校验缓存不可用时应Fail而非抛异常()
    {
        var (options, http) = CreatePipelineWith(new UnavailableCacheTokenService());
        http.Request.Headers[TokenConstants.Authentication] = "Bearer any-token";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };

        // 缓存不可用：认证失败（401），不得把 InvalidOperationException 抛出认证管道（500）
        await options.Events.OnTokenValidated(validated);

        Assert.NotNull(validated.Result?.Failure);
        Assert.Contains("会话校验", validated.Result!.Failure!.Message);
        Assert.False(http.Items.ContainsKey(TokenConstants.LoginUserKey));
    }

    [Fact]
    public async Task 会话缺失时应Fail()
    {
        var (options, _, http) = CreatePipeline();
        http.Request.Headers[TokenConstants.Authentication] = "Bearer revoked-token";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };
        await options.Events.OnTokenValidated(validated);

        Assert.NotNull(validated.Result?.Failure);
        Assert.Null(CurrentUserAmbient.Current);
    }

    [Fact]
    public async Task clientid头与令牌claim不一致时应Fail()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["t1"] = User(1);
        http.Request.Headers[TokenConstants.Authentication] = "Bearer t1";
        http.Request.Headers[TokenConstants.ClientId] = "other-client";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };
        await options.Events.OnTokenValidated(validated);

        Assert.NotNull(validated.Result?.Failure);
    }

    [Fact]
    public async Task JsonWebToken形态_clientid一致应通过并交接LoginUser()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["t1"] = User(1);
        http.Request.Headers[TokenConstants.Authentication] = "Bearer t1";
        http.Request.Headers[TokenConstants.ClientId] = "c1";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JsonWebTokenWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(TokenConstants.ClientIdClaim, "c1")]))
        };
        await options.Events.OnTokenValidated(validated);

        Assert.Null(validated.Result?.Failure);
        var loginUser = Assert.IsType<LoginUser>(http.Items[TokenConstants.LoginUserKey]);
        Assert.Equal(1, loginUser.UserId);
        Assert.Equal("c1", loginUser.ClientId);
        Assert.Equal("c1", loginUser.ClientKey);
    }

    [Fact]
    public async Task JsonWebToken形态_clientid不一致应Fail()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["t1"] = User(1);
        http.Request.Headers[TokenConstants.Authentication] = "Bearer t1";
        http.Request.Headers[TokenConstants.ClientId] = "other-client";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JsonWebTokenWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(TokenConstants.ClientIdClaim, "c1")]))
        };
        await options.Events.OnTokenValidated(validated);

        Assert.NotNull(validated.Result?.Failure);
    }

    [Fact]
    public async Task 已验签clientid应覆盖会话旧快照()
    {
        var (options, tokens, http) = CreatePipeline();
        var stale = User(1);
        stale.ClientId = "old-client";
        stale.ClientKey = "old-client";
        tokens.Sessions["t1"] = stale;
        http.Request.Headers[TokenConstants.Authentication] = "Bearer t1";
        http.Request.Headers[TokenConstants.ClientId] = "c1";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = JwtWithClient("c1"),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };

        await options.Events.OnTokenValidated(validated);

        Assert.Null(validated.Result?.Failure);
        var loginUser = Assert.IsType<LoginUser>(http.Items[TokenConstants.LoginUserKey]);
        Assert.Equal("c1", loginUser.ClientId);
        Assert.Equal("c1", loginUser.ClientKey);
    }

    [Fact]
    public async Task 令牌缺少clientid声明时应Fail()
    {
        var (options, tokens, http) = CreatePipeline();
        tokens.Sessions["t1"] = User(1);
        http.Request.Headers[TokenConstants.Authentication] = "Bearer t1";

        var received = new MessageReceivedContext(http, Scheme, options);
        await options.Events.OnMessageReceived(received);
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            SecurityToken = new JwtSecurityToken(),
            Principal = new ClaimsPrincipal(new ClaimsIdentity())
        };

        await options.Events.OnTokenValidated(validated);

        Assert.NotNull(validated.Result?.Failure);
        Assert.Equal("非法请求，客户端id无效", validated.Result!.Failure!.Message);
        Assert.False(http.Items.ContainsKey(TokenConstants.LoginUserKey));
    }

    [Fact]
    public async Task OnChallenge应输出HTTP200与401业务码()
    {
        var (options, _, http) = CreatePipeline();
        var body = await InvokeChallengeAsync(options, http, null);

        Assert.Equal(200, http.Response.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(401, document.RootElement.GetProperty("code").GetInt32());
        Assert.Equal("登录状态无效，请重新登录", document.RootElement.GetProperty("msg").GetString());
    }

    [Fact]
    public async Task OnChallenge令牌过期时返回固定中文提示且不透出框架原文()
    {
        var (options, _, http) = CreatePipeline();
        var failure = new SecurityTokenExpiredException("The token expired at '12/15/2026 06:07:44'.");

        var body = await InvokeChallengeAsync(options, http, failure, failure.Message);

        Assert.Equal(200, http.Response.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(401, document.RootElement.GetProperty("code").GetInt32());
        Assert.Equal("登录已过期，请重新登录", document.RootElement.GetProperty("msg").GetString());
        Assert.DoesNotContain("The token expired", body);
        Assert.DoesNotContain("12/15/2026", body);
    }

    [Fact]
    public async Task OnChallenge嵌套过期异常仍识别为登录已过期()
    {
        var (options, _, http) = CreatePipeline();
        var failure = new InvalidOperationException(
            "outer",
            new SecurityTokenExpiredException("The token expired at '12/15/2026 06:07:44'."));

        var body = await InvokeChallengeAsync(options, http, failure, "outer");

        using var document = JsonDocument.Parse(body);
        Assert.Equal("登录已过期，请重新登录", document.RootElement.GetProperty("msg").GetString());
    }

    [Fact]
    public async Task OnChallenge非过期失败时忽略错误描述中的英文原文()
    {
        var (options, _, http) = CreatePipeline();
        var failure = new InvalidOperationException("The token expired at '12/15/2026 06:07:44'.");

        var body = await InvokeChallengeAsync(options, http, failure, failure.Message);

        using var document = JsonDocument.Parse(body);
        Assert.Equal("登录状态无效，请重新登录", document.RootElement.GetProperty("msg").GetString());
        Assert.DoesNotContain("The token expired", body);
        Assert.DoesNotContain("12/15/2026", body);
    }

    private static async Task<string> InvokeChallengeAsync(
        JwtBearerOptions options,
        HttpContext http,
        Exception? failure,
        string? errorDescription = null)
    {
        // 上下文类型与构造参数从委托签名反射取得，适配框架版本间类型名/构造变化
        var ctxType = options.Events.OnChallenge.Method.GetParameters()[0].ParameterType;
        var ctor = ctxType.GetConstructors()[0];
        var args = ctor.GetParameters().Select(p => p.ParameterType switch
        {
            var t when t == typeof(HttpContext) => (object)http,
            var t when t == typeof(AuthenticationScheme) => Scheme,
            var t when t == typeof(JwtBearerOptions) => options,
            _ => null!
        }).ToArray();
        var challenge = ctor.Invoke(args);
        if (failure is not null)
        {
            ((dynamic)challenge).AuthenticateFailure = failure;
        }
        if (errorDescription is not null)
        {
            ((dynamic)challenge).ErrorDescription = errorDescription;
        }

        await options.Events.OnChallenge((dynamic)challenge);

        http.Response.Body.Position = 0;
        return await new StreamReader(http.Response.Body, Encoding.UTF8).ReadToEndAsync();
    }

    [Fact]
    public void 签名密钥缺失时认证Options应可构建并使用占位密钥()
    {
        // 未安装态没有 Jwt:IssuerSigningKey：认证 handler 初始化不得抛异常（否则首个请求即 500，
        // 连 [AllowAnonymous] 的 /install/* 也进不去）；应退化为进程内占位密钥，使匿名端点正常工作。
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminAuthentication(configuration);
        var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        var key = options.TokenValidationParameters.IssuerSigningKey;
        Assert.NotNull(key);
        Assert.True(key!.KeySize >= 256, $"占位密钥位数不足：{key.KeySize}");
    }
}
