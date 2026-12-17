using System.IdentityModel.Tokens.Jwt;
using System.Text;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Authentication;

/// <summary>
/// JWT 认证 + 会话双重校验装配
/// 1) token 读取顺序 Query → Header → Cookie（SSE EventSource 依赖 Query 传 token，源端同语义）；
/// 2) JwtBearer 校验签名/过期 → OnTokenValidated 二次校验会话（不存在即 401，实现踢人/顶线/登出即时失效）；
/// 3) clientid Header 与 token 内 clientid claim 一致性（源 SecurityConfig 拦截器）；
/// 4) 校验通过后把 LoginUser 写入请求上下文（ICurrentUser 实现，数据权限/审计消费）。
/// 属表示层集成：JwtBearer 事件绑定 HTTP 管道，故位于 Api 而非 Infrastructure。
/// </summary>
public static partial class AuthenticationExtensions
{
    /// <summary>安装向导路由前缀：安装期缓存/数据库未就绪，跳过 JWT 会话校验（端点自带一次性令牌）。</summary>
    private const string InstallPathPrefix = "/install";

    /// <summary>鉴权 challenge 错误体口径：与全局 JSON 管线一致（camelCase、忽略 null）。</summary>
    private static readonly System.Text.Json.JsonSerializerOptions ChallengeJsonOptions =
        MudAdmin.Api.Serialization.Json.MudAdminJsonOptions.Create();

    public static IServiceCollection AddMudAdminAuthentication(this IServiceCollection services,
        IConfiguration configuration)
    {
        // JwtOptions 的唯一绑定点在基础设施（AddMudAdminInfrastructure），此处只做一次节→实例读取，
        // 用于构造 JwtBearer 校验参数（不能在 AddJwtBearer 回调里解析 DI）。
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
                // 签名密钥缺失/过短时不能在此抛异常：JwtBearer 的 options 委托在首个请求初始化 handler 时执行，
                // 一旦抛出，连 [AllowAnonymous] 的 /install/* 也会 500，安装向导永远进不去（首装死锁）。
                // 这里退化为进程内随机占位密钥，使 handler 能初始化：匿名端点正常工作，任何带 token 的请求
                // 因验签失败按 401 处理；"已安装却缺密钥"由启动自检 ConfigConsistencyValidator 拒绝启动兜底。
                var signingKeyBytes = string.IsNullOrWhiteSpace(jwt.IssuerSigningKey)
                    ? null
                    : Encoding.UTF8.GetBytes(jwt.IssuerSigningKey);
                if (signingKeyBytes is null || signingKeyBytes.Length < 32)
                {
                    signingKeyBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
                }

                options.RequireHttpsMetadata = false;
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };

                // token 多来源读取（源 sa-token：Header/Cookie/Query）
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        // 安装向导端点自带一次性令牌机制，且安装期缓存/数据库尚未配置：
                        // 浏览器残留旧 token 时若继续走会话校验，会因 Redis 未配置抛异常打断 /install/*。
                        if (context.Request.Path.StartsWithSegments(InstallPathPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            return Task.CompletedTask;
                        }

                        var accessToken = ExtractToken(context.Request);
                        // 单一事实来源：会话校验/clientid 校验必须复用同一凭证，
                        // 否则 Query/Header 携带不同 token 时两道校验错位（身份混淆）
                        context.HttpContext.Items[TokenConstants.Authentication] = accessToken;
                        if (!string.IsNullOrEmpty(accessToken))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    },

                    OnTokenValidated = async context =>
                    {
                        var http = context.HttpContext;
                        var rawToken = http.Items[TokenConstants.Authentication] as string;
                        if (string.IsNullOrEmpty(rawToken))
                        {
                            context.Fail("缺少令牌");
                            return;
                        }

                        var tokenService = http.RequestServices.GetRequiredService<ITokenService>();
                        LoginUser? loginUser;
                        try
                        {
                            loginUser = await tokenService.LoadSessionAsync(rawToken, http.RequestAborted);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // 缓存不可用（未安装/连接中断/超时）：按认证失败处理，避免 500 与堆栈外泄
                            Log.SessionCacheUnavailable(
                                http.RequestServices.GetRequiredService<ILoggerFactory>()
                                    .CreateLogger(typeof(AuthenticationExtensions)),
                                ex);
                            context.Fail("会话校验暂时不可用，请稍后重试");
                            return;
                        }
                        if (loginUser is null)
                        {
                            // 会话已失效（登出/被踢/过期）→ 401
                            context.Fail("会话已失效");
                            return;
                        }

                        // clientid 一致性（源端：请求头 clientid 必须与 token 内一致）
                        var headerClientId = http.Request.Headers[TokenConstants.ClientId].ToString();
                        if (string.IsNullOrEmpty(headerClientId))
                        {
                            headerClientId = http.Request.Query[TokenConstants.ClientId].ToString();
                        }
                        // 从 Principal 读 claim：.NET 10 JwtBearer 默认 JsonWebTokenHandler，
                        // SecurityToken 是 JsonWebToken 而非 JwtSecurityToken，直接强转会丢 claim
                        var tokenClientId = context.Principal?.FindFirst(TokenConstants.ClientIdClaim)?.Value
                            ?? (context.SecurityToken as JwtSecurityToken)?.Claims
                                .FirstOrDefault(c => c.Type == TokenConstants.ClientIdClaim)?.Value;
                        if (string.IsNullOrWhiteSpace(tokenClientId)
                            || (!string.IsNullOrEmpty(headerClientId) && headerClientId != tokenClientId))
                        {
                            context.Fail("非法请求，客户端id无效");
                            return;
                        }
                        // 已验签 claim 是客户端域的唯一真相源，覆盖会话旧快照并同步 ClientKey 重建约定。
                        loginUser.ClientId = tokenClientId;
                        loginUser.ClientKey = tokenClientId;

                        // 会话加载成功 → LoginUser 交接给 CurrentUserScopeMiddleware 写入环境值。
                        // 不在本事件内写 AsyncLocal：异步方法内的 AsyncLocal 写入不会上溯到调用方，
                        // 认证事件里写入下游管道读不到；Items 交接 + 中间件起点写入才可靠。
                        http.Items[TokenConstants.LoginUserKey] = loginUser;
                    },

                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        context.Response.ContentType = "application/json;charset=utf-8";
                        // 不透出框架异常原文（英文且带令牌时间），按失败原因返回固定中文提示
                        var message = IsTokenExpired(context.AuthenticateFailure)
                            ? "登录已过期，请重新登录"
                            : "登录状态无效，请重新登录";
                        var body = System.Text.Json.JsonSerializer.Serialize(
                            MudAdmin.SharedKernel.Domain.R.Fail(
                                MudAdmin.SharedKernel.Domain.HttpStatus.Unauthorized, message),
                            ChallengeJsonOptions);
                        await context.Response.WriteAsync(body);
                    }
                };
            });

        // 默认要求认证：漏标 [Authorize] 的端点不再静默匿名开放，匿名端点必须显式 [AllowAnonymous]
        services.AddAuthorization(options =>
            options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().Build());
        return services;
    }

    /// <summary>按 Query → Header → Cookie 顺序提取 token（去掉 Bearer 前缀）</summary>
    public static string? ExtractToken(HttpRequest request)
    {
        var token = request.Query[TokenConstants.Authentication].ToString();
        if (string.IsNullOrEmpty(token))
        {
            token = request.Headers[TokenConstants.Authentication].ToString();
        }
        if (string.IsNullOrEmpty(token))
        {
            token = request.Cookies[TokenConstants.Authentication];
        }
        return StripPrefix(token);
    }

    private static string? StripPrefix(string? token)
        => string.IsNullOrEmpty(token)
            ? token
            : (token.StartsWith(TokenConstants.Prefix, StringComparison.Ordinal)
                ? token[TokenConstants.Prefix.Length..]
                : token);

    private static bool IsTokenExpired(Exception? exception)
        => exception switch
        {
            null => false,
            SecurityTokenExpiredException => true,
            AggregateException aggregate => aggregate.InnerExceptions.Any(IsTokenExpired),
            _ => IsTokenExpired(exception.InnerException)
        };

    /// <summary>读取当前登录用户（调试/诊断用；业务代码请注入 ICurrentUser）</summary>
    public static LoginUser? GetLoginUser(this HttpContext context) => CurrentUserAmbient.Current;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "会话校验失败（缓存不可用），本次请求按未登录处理")]
        public static partial void SessionCacheUnavailable(ILogger logger, Exception exception);
    }
}
