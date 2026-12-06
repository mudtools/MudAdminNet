using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Identity;

/// <summary>登录令牌签发辅助；欢迎消息按「客户端 + 用户」签发一次性票据，登录入口与入口兑换共用。</summary>
public sealed partial class LoginTokenIssuer(
    ITokenService tokenService,
    TimeProvider timeProvider,
    ICacheStore cache,
    IClientPolicyReader clientPolicyReader,
    ILogger<LoginTokenIssuer> logger)
{
    private const int WelcomeTicketTtlSeconds = 120;

    public async Task<LoginVo> IssueAsync(LoginUser loginUser, string clientId,
        string? deviceId, string? clientVersion, CancellationToken ct = default)
    {
        var policy = await RequirePolicyAsync(clientId, ct);
        var vo = await IssueCoreAsync(loginUser, clientId, policy, deviceId, clientVersion, ct: ct);
        await TryIssueWelcomeTicketAsync(loginUser.UserId, clientId, ct);
        return vo;
    }

    public async Task<LoginVo> IssueCoreAsync(LoginUser loginUser, string clientId, ClientPolicy policy,
        string? deviceId, string? clientVersion, bool resetDeviceRevocation = true, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        var accessSeconds = Math.Min(policy.ActiveTimeout, policy.Timeout);
        var device = NormalizeDeviceId(deviceId, policy.DeviceType);
        if (!resetDeviceRevocation
            && await tokenService.IsDeviceRevokedAsync(loginUser.UserId ?? 0, device, ct))
        {
            throw new NotLoginException("当前设备已被撤销，请重新登录");
        }
        // 令牌 claims 与 session 快照共用 LoginUser，客户端和设备字段必须在签发前就绪。
        loginUser.ClientId = clientId;
        loginUser.ClientKey = clientId;
        loginUser.DeviceType = policy.DeviceType;
        loginUser.DeviceId = device;
        loginUser.ClientVersion = clientVersion;

        var accessToken = await tokenService.CreateAccessTokenAsync(loginUser, clientId, accessSeconds, ct);
        var refreshToken = tokenService.CreateRefreshToken();
        var absoluteExpire = now.AddSeconds(policy.Timeout).ToUnixTimeMilliseconds();

        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = now.AddSeconds(accessSeconds).ToUnixTimeMilliseconds();
        loginUser.AbsoluteExpireTime = absoluteExpire;

        if (resetDeviceRevocation)
        {
            await tokenService.ClearDeviceRevocationAsync(loginUser.UserId ?? 0, device, ct);
        }
        await tokenService.SaveSessionAsync(accessToken, loginUser, TimeSpan.FromSeconds(accessSeconds), ct);
        try
        {
            await tokenService.StoreRefreshTokenAsync(refreshToken,
                new RefreshTokenInfo(loginUser.UserId ?? 0, accessToken, clientId, policy.Domain,
                    device, clientVersion, absoluteExpire),
                TimeSpan.FromSeconds(policy.Timeout), ct);
        }
        catch
        {
            await tokenService.RevokeAsync(accessToken, ct);
            throw;
        }

        return new LoginVo
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpireIn = accessSeconds,
            RefreshExpireIn = policy.Timeout,
            ClientId = clientId,
            Scope = string.Join(",", loginUser.MenuPermission)
        };
    }

    public async Task<ClientPolicy> RequirePolicyAsync(string clientId, CancellationToken ct = default)
    {
        var policy = await clientPolicyReader.GetAsync(clientId, ct);
        if (policy is not { Enabled: true })
        {
            throw new ServiceException(ErrorCodes.ClientDisabled, "客户端不存在或已停用");
        }
        return policy;
    }

    private static string NormalizeDeviceId(string? deviceId, string deviceType)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return $"{(deviceType == "app" ? "app" : "web")}-{Guid.NewGuid():N}";
        }
        var value = deviceId.Trim();
        if (value.Length > 128 || value.Any(character => !char.IsAsciiLetterOrDigit(character)
                                                         && character is not ('-' or '_' or '.' or ':')))
        {
            throw new ServiceException("设备标识格式无效");
        }
        return value;
    }

    /// <summary>
    /// 补签发欢迎票据（入口兑换等非登录入口使用）：与登录同样按客户端隔离、一次性、写失败不影响主流程。
    /// </summary>
    internal Task IssueWelcomeTicketAsync(long? userId, string clientId, CancellationToken ct = default)
        => TryIssueWelcomeTicketAsync(userId, clientId, ct);

    private async Task TryIssueWelcomeTicketAsync(long? userId, string clientId, CancellationToken ct)
    {
        if (userId is not { } id || string.IsNullOrWhiteSpace(clientId))
        {
            return;
        }

        try
        {
            await cache.SetAsync(CacheConstants.WelcomeTicket(clientId, id), "1",
                TimeSpan.FromSeconds(WelcomeTicketTtlSeconds), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning1(logger, ex, id);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录欢迎票据写入失败（不影响登录结果）：userId={UserId}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, long userId);
    }
}
