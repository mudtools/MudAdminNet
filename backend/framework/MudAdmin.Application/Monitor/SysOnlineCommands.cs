using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.Monitor;

/// <summary>强制指定账号下线（对应源 DELETE /monitor/online/{tokenId}；按令牌定位账号，会话不存在时静默成功）</summary>
public sealed record ForceLogoutCommand(string TokenId) : ICommand<object?>;

/// <summary>强退当前账号下指定设备（对应源 DELETE /monitor/online/myself/{tokenId}）</summary>
public sealed record RemoveSelfOnlineCommand(string TokenId) : ICommand<object?>;

/// <summary>强制下线 Handler（撤销该账号全部会话 + refresh 记录 + SSE 联动关闭）</summary>
public sealed class ForceLogoutCommandHandler(
    ITokenService tokenService,
    IUserSessionManager sessionManager)
    : ICommandHandler<ForceLogoutCommand, object?>
{
    public async ValueTask<object?> Handle(ForceLogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.TokenId))
        {
            return null;
        }

        // 在线用户页按账号聚合展示，强退语义是“把这个人踢下线”：
        // 只撤销当前令牌会留下同一账号的历史会话，刷新后该账号又以旧会话出现在列表里。
        var session = await tokenService.LoadSessionAsync(command.TokenId, cancellationToken);
        if (session?.UserId is { } userId)
        {
            await sessionManager.RevokeByUserAsync(userId, cancellationToken);
            return null;
        }

        // 会话已失效（或无法定位账号）：按令牌幂等撤销
        await sessionManager.RevokeByTokenAsync(command.TokenId, cancellationToken);
        return null;
    }
}

/// <summary>强退自身设备 Handler（源 remove：令牌必须属于当前登录账号）</summary>
public sealed class RemoveSelfOnlineCommandHandler(
    ITokenService tokenService,
    IUserSessionManager sessionManager,
    ICurrentUser currentUser,
    ICacheAdmin cacheAdmin,
    IUserDeviceStore devices)
    : ICommandHandler<RemoveSelfOnlineCommand, object?>
{
    public async ValueTask<object?> Handle(RemoveSelfOnlineCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.TokenId))
        {
            return null;
        }

        var session = await tokenService.LoadSessionAsync(command.TokenId, cancellationToken);
        if (session is null)
        {
            return null;
        }
        // fail-closed：当前用户不可知时拒绝，绝不跳过归属比对
        if (currentUser.UserId is not { } currentId || session.UserId != currentId)
        {
            throw new NotLoginException();
        }

        // 个人中心按设备展示：强制下线语义是“踢掉这台设备”，
        // 同一设备重复登录留下的历史令牌一并撤销，否则刷新后旧会话会再次顶上来。
        var signature = OnlineDeviceSignature.Of(session);
        foreach (var token in await CollectDeviceTokensAsync(currentId, signature, cancellationToken))
        {
            await sessionManager.RevokeByTokenAsync(token, cancellationToken);
        }
        if (!string.IsNullOrEmpty(session.DeviceId))
        {
            await devices.DeleteByDeviceAsync(currentId, session.DeviceId, cancellationToken);
        }
        return null;
    }

    /// <summary>枚举当前用户名下与目标设备指纹一致的全部会话令牌</summary>
    private async Task<HashSet<string>> CollectDeviceTokensAsync(long userId, string signature,
        CancellationToken ct)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in await cacheAdmin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", ct: ct))
        {
            var token = key.StartsWith(TokenConstants.LoginTokenPrefix, StringComparison.Ordinal)
                ? key[TokenConstants.LoginTokenPrefix.Length..]
                : key;
            var session = await tokenService.LoadSessionAsync(token, ct);
            if (session is not null
                && session.UserId == userId
                && OnlineDeviceSignature.Of(session) == signature)
            {
                tokens.Add(token);
            }
        }
        return tokens;
    }
}