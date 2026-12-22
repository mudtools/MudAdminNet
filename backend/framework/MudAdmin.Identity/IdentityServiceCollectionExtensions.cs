using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Identity.Security;
using MudAdmin.Identity.Social;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Identity;

/// <summary>
/// 身份适配器装配：密码校验、JWT 令牌与会话、登录策略、第三方登录。
/// </summary>
public static class IdentityServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        // 当前用户上下文已下沉到 MudAdmin.Hosting（Web/执行端组合根各自 TryAdd），
        // 此处不再注册，避免 Identity 反向依赖宿主装配。

        // 密码哈希端口（BCrypt，兼容 hutool 存量哈希；不引入 ASP.NET Core Identity 管线）
        // 覆盖执行端组合根的 NullPasswordVerifier，RemoveAll 保证单一有效描述符
        services.RemoveAll<IPasswordVerifier>();
        services.AddSingleton<IPasswordVerifier, BcryptPasswordService>();

        // JWT 令牌 + 会话
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IUserSessionManager, UserSessionManager>();
        services.AddScoped<IRequestUserResolver, RequestUserResolver>();

        // 登录策略与用户装配
        services.Configure<AuthOptions>(configuration.GetSection("Auth"));
        services.AddScoped<ILoginUserBuilder, LoginUserBuilder>();
        services.AddScoped<LoginTokenIssuer>();
        services.AddScoped<PasswordLockPolicy>();
        services.AddScoped<IAuthStrategy, PasswordAuthStrategy>();
        services.AddScoped<IAuthStrategy, SmsAuthStrategy>();
        services.AddScoped<IAuthStrategy, EmailAuthStrategy>();
        services.AddScoped<IAuthStrategy, SocialAuthStrategy>();
        services.AddScoped<IAuthStrategy, XcxAuthStrategy>();

        // 第三方登录（内置 gitee/github/wechat/qq/weibo 等平台目录
        // OAuth2 握手已落地，未收录平台配置 token-url/user-info-url 后走通用标准流程）
        services.Configure<SocialOptions>(configuration.GetSection("JustAuth"));
        // 出站 OAuth 调用命名客户端：15s 超时 + Polly 标准弹性（重试/超时）
        services.AddHttpClient(SocialAuthProvider.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15))
            .AddStandardResilienceHandler();
        services.AddScoped<ISocialAuthProvider, SocialAuthProvider>();

        return services;
    }
}
