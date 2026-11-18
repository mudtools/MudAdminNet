using Mediator;

using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Application.Auth;

/// <summary>登录命令（对应源 POST /auth/login，body=LoginBody）</summary>
public sealed record LoginCommand(LoginBody Body) : ICommand<LoginVo>;

/// <summary>登出命令（对应源 POST /auth/logout；header 携带 token）</summary>
public sealed record LogoutCommand(string? Token) : ICommand<bool>;

/// <summary>
/// 登录 Handler：按 grantType 路由到 IAuthStrategy（源端策略模式 1:1）。
/// </summary>
public sealed class LoginCommandHandler(IEnumerable<IAuthStrategy> strategies) : ICommandHandler<LoginCommand, LoginVo>
{
    public async ValueTask<LoginVo> Handle(LoginCommand command, CancellationToken ct)
    {
        var grantType = command.Body.GrantType?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(grantType))
        {
            throw new ServiceException("授权类型不能为空");
        }

        var strategy = strategies.FirstOrDefault(s => s.GrantType == grantType)
                       ?? throw new ServiceException($"暂不支持该授权类型：{grantType}");
        return await strategy.LoginAsync(command.Body, ct);
    }
}

/// <summary>
/// 登出 Handler：删除会话 + 对应 refresh 记录（源端 logout 语义，幂等）。
/// </summary>
public sealed class LogoutCommandHandler(ITokenService tokenService)
    : ICommandHandler<LogoutCommand, bool>
{
    public async ValueTask<bool> Handle(LogoutCommand command, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(command.Token))
        {
            return true; // 无令牌视为已登出（源端幂等）
        }

        await tokenService.RevokeAsync(command.Token, ct);
        return true;
    }
}

/// <summary>刷新令牌（POST /auth/refresh；refresh 单次使用，轮换 access + refresh）</summary>
public sealed record RefreshTokenCommand(string? RefreshToken) : ICommand<LoginVo>;

/// <summary>
/// 刷新 Handler：兑换 refresh 记录 → 校验会话仍在 → 轮换令牌。
/// 会话已过期（超过 access 有效期）时不自动重建，要求重新登录（与源端"续期仅延长会话"语义一致）。
/// </summary>
public sealed class RefreshTokenCommandHandler(ITokenService tokenService, IOptions<AuthOptions> options)
    : ICommandHandler<RefreshTokenCommand, LoginVo>
{
    public async ValueTask<LoginVo> Handle(RefreshTokenCommand command, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            throw new NotLoginException("刷新令牌不能为空");
        }

        var info = await tokenService.RedeemRefreshTokenAsync(command.RefreshToken, ct)
                   ?? throw new NotLoginException("刷新令牌无效或已使用");

        var loginUser = await tokenService.LoadSessionAsync(info.AccessToken, ct)
                        ?? throw new NotLoginException("登录已过期，请重新登录");

        var auth = options.Value;
        var accessToken = await tokenService.CreateAccessTokenAsync(loginUser, info.ClientId,
            auth.AccessTokenExpiresSeconds, ct);
        var refreshToken = tokenService.CreateRefreshToken();

        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                               + auth.AccessTokenExpiresSeconds * 1000;

        // 轮换：旧 access 会话立即失效，避免旧令牌继续可用
        await tokenService.RemoveSessionAsync(info.AccessToken, ct);
        await tokenService.SaveSessionAsync(accessToken, loginUser,
            TimeSpan.FromSeconds(auth.AccessTokenExpiresSeconds), ct);
        await tokenService.StoreRefreshTokenAsync(refreshToken,
            new RefreshTokenInfo(loginUser.UserId ?? 0, accessToken, info.ClientId),
            TimeSpan.FromSeconds(auth.RefreshTokenExpiresSeconds), ct);

        return new LoginVo
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpireIn = auth.AccessTokenExpiresSeconds,
            RefreshExpireIn = auth.RefreshTokenExpiresSeconds,
            ClientId = info.ClientId,
            Scope = string.Join(",", loginUser.MenuPermission)
        };
    }
}

/// <summary>当前用户信息查询（对应源 GET /system/user/getInfo：user/roles/permissions）</summary>
public sealed record GetUserInfoQuery : IQuery<UserInfoVo>;
