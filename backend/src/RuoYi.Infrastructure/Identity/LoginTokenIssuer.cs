using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 登录令牌签发辅助（各登录策略共用：签发 access/refresh → 写 Redis 会话与 refresh 记录 → 组装 LoginVo）。
/// 源端对应 LoginHelper.login + StpUtil 后处理；职责与 PasswordAuthStrategy 的原内联逻辑一致，抽离供 sms/email/social/xcx 复用。
/// <para>
/// 同时是"登录成功"的唯一漏斗：登录欢迎票据在这里写入，因此新增登录方式只要走本类就不会漏推欢迎消息
/// （刷新令牌不经本类 → 天然不重复推，见 docs/login-welcome-push-plan.md ADR-3）。
/// </para>
/// </summary>
public sealed partial class LoginTokenIssuer(
    ITokenService tokenService,
    IOptions<AuthOptions> options,
    TimeProvider timeProvider,
    ICacheStore cache,
    ILogger<LoginTokenIssuer> logger)
{
    /// <summary>票据有效期（秒）：覆盖"登录 → 首屏加载 → 建连"的慢网尾部，过期即自然丢弃</summary>
    private const int WelcomeTicketTtlSeconds = 120;

    public async Task<LoginVo> IssueAsync(LoginUser loginUser, string clientId, CancellationToken ct = default)
    {
        var auth = options.Value;

        var accessToken = await tokenService.CreateAccessTokenAsync(loginUser, clientId,
            auth.AccessTokenExpiresSeconds, ct);
        var refreshToken = tokenService.CreateRefreshToken();

        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = timeProvider.GetUtcNow().ToUnixTimeMilliseconds()
                               + auth.AccessTokenExpiresSeconds * 1000;

        // 会话必须在 Token/RefreshToken/ExpireTime 补齐后写入（登出/续期依赖完整快照）
        await tokenService.SaveSessionAsync(accessToken, loginUser,
            TimeSpan.FromSeconds(auth.AccessTokenExpiresSeconds), ct);
        await tokenService.StoreRefreshTokenAsync(refreshToken,
            new RefreshTokenInfo(loginUser.UserId ?? 0, accessToken, clientId),
            TimeSpan.FromSeconds(auth.RefreshTokenExpiresSeconds), ct);

        await TryIssueWelcomeTicketAsync(loginUser.UserId, ct);

        return new LoginVo
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpireIn = auth.AccessTokenExpiresSeconds,
            RefreshExpireIn = auth.RefreshTokenExpiresSeconds,
            ClientId = clientId,
            Scope = string.Join(",", loginUser.MenuPermission)
        };
    }

    /// <summary>
    /// 写登录欢迎票据（SSE 建连时 GETDEL 一次性消费）。
    /// 推送是旁路能力：缓存抖动不得让登录失败，故整体兜底为 Warning 日志。
    /// </summary>
    private async Task TryIssueWelcomeTicketAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } id)
        {
            return;
        }

        try
        {
            await cache.SetAsync(CacheConstants.WelcomeTicketKey + id, "1",
                TimeSpan.FromSeconds(WelcomeTicketTtlSeconds), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning1(logger, ex, id);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录欢迎票据写入失败（不影响登录结果）：userId={UserId}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, long userId);
    }
}
