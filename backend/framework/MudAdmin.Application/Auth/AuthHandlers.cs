using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.Auth;

/// <summary>登录命令（对应源 POST /auth/login，body=LoginBody）</summary>
public sealed record LoginCommand(LoginBody Body) : ICommand<LoginVo>;

/// <summary>登出命令（对应源 POST /auth/logout；header 携带 token）</summary>
public sealed record LogoutCommand(string? Token) : ICommand<bool>;

/// <summary>
/// 登录 Handler：按 grantType 路由到 IAuthStrategy（源端策略模式 1:1）。
/// </summary>
public sealed class LoginCommandHandler(
    IEnumerable<IAuthStrategy> strategies,
    IClientPolicyReader clientPolicyReader,
    IClientInfo clientInfo,
    IOptions<AuthOptions> options)
    : ICommandHandler<LoginCommand, LoginVo>
{
    public async ValueTask<LoginVo> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var grantType = command.Body.GrantType?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(grantType))
        {
            throw new ServiceException("授权类型不能为空");
        }

        var strategy = strategies.FirstOrDefault(s => s.GrantType == grantType)
                       ?? throw new ServiceException($"暂不支持该授权类型：{grantType}");
        var clientId = string.IsNullOrWhiteSpace(command.Body.ClientId)
            ? options.Value.DefaultClientId
            : command.Body.ClientId.Trim();
        var policy = ClientPolicyValidator.RequireEnabled(
            await clientPolicyReader.GetAsync(clientId, cancellationToken), clientId);
        ClientPolicyValidator.Validate(policy, grantType, command.Body.DeviceType, command.Body.ClientVersion,
            clientInfo.Ip, clientInfo.RequestPath);

        command.Body.ClientId = clientId;
        command.Body.DeviceType = string.IsNullOrWhiteSpace(command.Body.DeviceType)
            ? policy.DeviceType
            : command.Body.DeviceType.Trim().ToLowerInvariant();
        return await strategy.LoginAsync(command.Body, cancellationToken);
    }
}

/// <summary>
/// 登出 Handler：删除会话 + 对应 refresh 记录 + 广播 session-revoked（源端 logout 语义，幂等）。
/// 必须经 <see cref="IUserSessionManager.RevokeByTokenAsync"/>（撤销与广播一次完成）：
/// 直接调 <see cref="ITokenService.RevokeAsync"/> 只影响当前节点，多副本部署下其他节点的 SSE 连接会继续收推送。
/// </summary>
public sealed class LogoutCommandHandler(IUserSessionManager sessionManager)
    : ICommandHandler<LogoutCommand, bool>
{
    public async ValueTask<bool> Handle(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.Token))
        {
            return true; // 无令牌视为已登出（源端幂等）
        }

        await sessionManager.RevokeByTokenAsync(command.Token, cancellationToken);
        return true;
    }
}

/// <summary>刷新令牌（POST /auth/refresh；refresh 单次使用，轮换 access + refresh）</summary>
public sealed record RefreshTokenCommand(string? RefreshToken, string? ClientVersion = null) : ICommand<LoginVo>;

/// <summary>
/// 刷新 Handler：兑换 refresh 记录（原子单次）→ 会话仍在则沿用快照，会话已过期则按 UserId 重建新鲜快照
/// （用户不存在/停用即拒绝）→ 轮换令牌。refresh 有效期自此真实生效，刷新顺带纠正权限快照陈旧。
/// </summary>
public sealed class RefreshTokenCommandHandler(
    ITokenService tokenService,
    IUserSessionManager sessionManager,
    IClientPolicyReader clientPolicyReader,
    IClientInfo clientInfo)
    : ICommandHandler<RefreshTokenCommand, LoginVo>
{
    public async ValueTask<LoginVo> Handle(RefreshTokenCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            throw new NotLoginException("刷新令牌不能为空");
        }

        var info = await tokenService.RedeemRefreshTokenAsync(command.RefreshToken, cancellationToken)
                   ?? throw new NotLoginException("刷新令牌无效或已使用");
        var policy = ClientPolicyValidator.RequireEnabled(
            await clientPolicyReader.GetAsync(info.ClientId, cancellationToken), info.ClientId);
        if (!string.IsNullOrEmpty(info.Domain)
            && !string.Equals(info.Domain, policy.Domain, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException(ErrorCodes.DomainMismatch, "客户端入口已变更，请重新登录");
        }
        ClientPolicyValidator.Validate(policy, policy.GrantTypes.Count > 0 ? policy.GrantTypes[0] : "password",
            policy.DeviceType, command.ClientVersion ?? info.ClientVersion, clientInfo.Ip, clientInfo.RequestPath);

        var now = DateTimeOffset.UtcNow;
        var absoluteExpire = info.AbsoluteExpireTime
                             ?? now.AddSeconds(policy.Timeout).ToUnixTimeMilliseconds();
        var remaining = TimeSpan.FromMilliseconds(absoluteExpire - now.ToUnixTimeMilliseconds());
        if (remaining <= TimeSpan.Zero)
        {
            throw new NotLoginException("登录已过期，请重新登录");
        }

        var loginUser = await tokenService.LoadSessionAsync(info.AccessToken, cancellationToken);
        if (loginUser is null)
        {
            loginUser = await sessionManager.RebuildAsync(info.UserId, info.ClientId, cancellationToken)
                        ?? throw new NotLoginException("登录已过期，请重新登录");
        }

        var accessSeconds = (long)Math.Min(policy.ActiveTimeout, remaining.TotalSeconds);
        var refreshSeconds = (long)remaining.TotalSeconds;
        // refresh 记录是本次轮换的真相源；不得沿用旧会话中的客户端或设备快照。
        loginUser.ClientId = info.ClientId;
        loginUser.ClientKey = info.ClientId;
        loginUser.DeviceId = info.DeviceId ?? loginUser.DeviceId;
        loginUser.DeviceType = policy.DeviceType;
        loginUser.ClientVersion = command.ClientVersion ?? info.ClientVersion;

        var accessToken = await tokenService.CreateAccessTokenAsync(loginUser, info.ClientId,
            accessSeconds, cancellationToken);
        var refreshToken = tokenService.CreateRefreshToken();

        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = now.AddSeconds(accessSeconds).ToUnixTimeMilliseconds();
        loginUser.AbsoluteExpireTime = absoluteExpire;

        await tokenService.StoreRefreshTokenAsync(refreshToken,
            new RefreshTokenInfo(info.UserId, accessToken, info.ClientId, policy.Domain,
                loginUser.DeviceId, loginUser.ClientVersion, absoluteExpire),
            remaining, cancellationToken);
        await tokenService.RemoveSessionAsync(info.AccessToken, cancellationToken);
        await tokenService.SaveSessionAsync(accessToken, loginUser,
            TimeSpan.FromSeconds(accessSeconds), cancellationToken);

        return new LoginVo
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpireIn = accessSeconds,
            RefreshExpireIn = refreshSeconds,
            ClientId = info.ClientId,
            Scope = string.Join(",", loginUser.MenuPermission)
        };
    }
}

/// <summary>当前用户信息查询（对应源 GET /system/user/getInfo：user/roles/permissions）</summary>
public sealed record GetUserInfoQuery : IQuery<UserInfoVo>;
