using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 登录令牌签发辅助（各登录策略共用：签发 access/refresh → 写 Redis 会话与 refresh 记录 → 组装 LoginVo）。
/// 源端对应 LoginHelper.login + StpUtil 后处理；职责与 PasswordAuthStrategy 的原内联逻辑一致，抽离供 sms/email/social/xcx 复用。
/// </summary>
public sealed class LoginTokenIssuer(ITokenService tokenService, IOptions<AuthOptions> options)
{
    public async Task<LoginVo> IssueAsync(LoginUser loginUser, string clientId, CancellationToken ct = default)
    {
        var auth = options.Value;

        var accessToken = await tokenService.CreateAccessTokenAsync(loginUser, clientId,
            auth.AccessTokenExpiresSeconds, ct);
        var refreshToken = tokenService.CreateRefreshToken();

        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                               + auth.AccessTokenExpiresSeconds * 1000;

        // 会话必须在 Token/RefreshToken/ExpireTime 补齐后写入（登出/续期依赖完整快照）
        await tokenService.SaveSessionAsync(accessToken, loginUser,
            TimeSpan.FromSeconds(auth.AccessTokenExpiresSeconds), ct);
        await tokenService.StoreRefreshTokenAsync(refreshToken,
            new RefreshTokenInfo(loginUser.UserId ?? 0, accessToken, clientId),
            TimeSpan.FromSeconds(auth.RefreshTokenExpiresSeconds), ct);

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
}