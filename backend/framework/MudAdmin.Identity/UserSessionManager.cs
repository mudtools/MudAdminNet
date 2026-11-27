using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Identity;

/// <summary>
/// 用户会话管理实现（auth-hardening-plan §3.3）：
/// 经用户令牌索引（login_user_tokens:{userId}）定位全部会话，撤销走 ITokenService.RevokeAsync
/// 并广播 session-revoked（SSE 按令牌联动关闭），刷新经 ILoginUserBuilder 重建快照并保留令牌三元组与剩余 TTL。
/// </summary>
public sealed partial class UserSessionManager(
    ICacheStore cache,
    ITokenService tokenService,
    IFreeSql fsql,
    ILoginUserBuilder loginUserBuilder,
    IPubSubBus bus,
    IUserDeviceStore devices,
    ILogger<UserSessionManager> logger) : IUserSessionManager
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public async Task RevokeByUserAsync(long userId, CancellationToken ct = default)
    {
        foreach (var token in await cache.SetMembersAsync(TokenService.UserIndexKey(userId), ct))
        {
            await RevokeAndNotifyAsync(userId, token, ct);
            // 索引中的陈旧成员（会话已自然过期）顺手清理
            await cache.SetRemoveAsync(TokenService.UserIndexKey(userId), token, ct);
        }

        // user 维度 refresh 反向索引（auth-security-remediation-plan S2）：
        // 会话令牌索引随会话过期后，refresh 记录仍存活的孤儿凭证在此兜底清理，
        // 改密/停用即时踢下线对离线设备同样闭环；陈旧成员顺手清理，与上方索引同模式。
        foreach (var refreshToken in await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(userId), ct))
        {
            await tokenService.RevokeRefreshTokenAsync(refreshToken, ct);
        }

        await RemovePushTokensAsync(() => devices.DeleteByUserAsync(userId, ct));
    }

    public async Task RevokeByTokenAsync(string accessToken, CancellationToken ct = default)
    {
        var session = await tokenService.LoadSessionAsync(accessToken, ct);
        await tokenService.RevokeAsync(accessToken, ct);
        // 广播载荷需要会话中的 UserId；会话已不存在时无 SSE 可联动，仅完成 refresh 兜底清理
        if (session?.UserId is { } userId)
        {
            await bus.PublishAsync(TokenConstants.SessionRevokedTopic,
                JsonSerializer.Serialize(new SessionRevoked(userId, accessToken), WebJson), ct);
            if (!string.IsNullOrEmpty(session.DeviceId)
                && (await cache.SetMembersAsync(TokenService.DeviceAccessIndexKey(userId, session.DeviceId), ct)).Count == 0)
            {
                await RemovePushTokensAsync(() => devices.DeleteByDeviceAsync(userId, session.DeviceId, ct));
            }
        }
    }

    public async Task RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl,
        CancellationToken ct = default)
    {
        var tokens = await tokenService.RevokeByDeviceAsync(userId, deviceId, revokedMarkerTtl, ct);
        foreach (var token in tokens)
        {
            await bus.PublishAsync(TokenConstants.SessionRevokedTopic,
                JsonSerializer.Serialize(new SessionRevoked(userId, token), WebJson), ct);
        }
        await RemovePushTokensAsync(() => devices.DeleteByDeviceAsync(userId, deviceId, ct));
    }

    public async Task RefreshByUserAsync(long userId, CancellationToken ct = default)
    {
        foreach (var token in await cache.SetMembersAsync(TokenService.UserIndexKey(userId), ct))
        {
            var session = await tokenService.LoadSessionAsync(token, ct);
            if (session is null)
            {
                await cache.SetRemoveAsync(TokenService.UserIndexKey(userId), token, ct);
                continue;
            }

            var snapshot = await RebuildAsync(userId, session.ClientKey, ct);
            if (snapshot is null)
            {
                // 用户已不存在/停用：刷新语义升级为撤销
                await RevokeAndNotifyAsync(userId, token, ct);
                continue;
            }

            var remaining = TimeSpan.FromMilliseconds(
                (session.ExpireTime ?? 0) - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (remaining <= TimeSpan.Zero)
            {
                await RevokeAndNotifyAsync(userId, token, ct);
                continue;
            }

            snapshot.Token = session.Token;
            snapshot.RefreshToken = session.RefreshToken;
            snapshot.ExpireTime = session.ExpireTime;
            snapshot.AbsoluteExpireTime = session.AbsoluteExpireTime;
            snapshot.ClientId = session.ClientId;
            snapshot.ClientKey = session.ClientKey;
            snapshot.DeviceType = session.DeviceType;
            snapshot.DeviceId = session.DeviceId;
            snapshot.ClientVersion = session.ClientVersion;
            snapshot.LoginTime = session.LoginTime;
            snapshot.Ipaddr = session.Ipaddr;
            snapshot.LoginLocation = session.LoginLocation;
            snapshot.Browser = session.Browser;
            snapshot.Os = session.Os;
            await tokenService.SaveSessionAsync(token, snapshot, remaining, ct);
        }
    }

    public async Task RevokeByRoleAsync(long roleId, CancellationToken ct = default)
    {
        foreach (var userId in await UserIdsOfRoleAsync(roleId, ct))
        {
            await RevokeByUserAsync(userId, ct);
        }
    }

    public async Task RefreshByRoleAsync(long roleId, CancellationToken ct = default)
    {
        foreach (var userId in await UserIdsOfRoleAsync(roleId, ct))
        {
            await RefreshByUserAsync(userId, ct);
        }
    }

    public async Task<LoginUser?> RebuildAsync(long userId, string? clientKey, CancellationToken ct = default)
    {
        var user = await fsql.Select<SysUser>().Where(a => a.UserId == userId).FirstAsync(ct);
        if (user is null || user.Status == SystemConstants.Disable)
        {
            return null;
        }

        return await loginUserBuilder.BuildAsync(user, clientKey, null, ct);
    }

    private Task<List<long>> UserIdsOfRoleAsync(long roleId, CancellationToken ct)
        => fsql.Select<SysUserRole>().Where(a => a.RoleId == roleId).ToListAsync(a => a.UserId, ct);

    /// <summary>撤销会话并逐令牌广播（SSE 各节点按 (userId, token) 关闭匹配连接）</summary>
    private async Task RemovePushTokensAsync(Func<Task> remove)
    {
        try
        {
            await remove();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.PushTokenCleanupFailed(logger, ex.GetType().Name);
        }
    }

    private async Task RevokeAndNotifyAsync(long userId, string token, CancellationToken ct)
    {
        await tokenService.RevokeAsync(token, ct);
        await bus.PublishAsync(TokenConstants.SessionRevokedTopic,
            JsonSerializer.Serialize(new SessionRevoked(userId, token), WebJson), ct);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "会话撤销后的设备推送令牌清理失败（异常 {ExceptionType}）")]
        public static partial void PushTokenCleanupFailed(ILogger logger, string exceptionType);
    }
}