using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Context;
using RuoYi.Application.Behaviors;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Application.Monitor;

/// <summary>强制指定会话下线（对应源 DELETE /monitor/online/{tokenId}；会话不存在时静默成功）</summary>
public sealed record ForceLogoutCommand(string TokenId) : ICommand<object?>;

/// <summary>强退当前账号下指定设备（对应源 DELETE /monitor/online/myself/{tokenId}）</summary>
public sealed record RemoveSelfOnlineCommand(string TokenId) : ICommand<object?>;

/// <summary>强制下线 Handler（源 kickoutByTokenValue：撤销会话 + refresh 记录）</summary>
public sealed class ForceLogoutCommandHandler(ITokenService tokenService) : ICommandHandler<ForceLogoutCommand, object?>
{
    public async ValueTask<object?> Handle(ForceLogoutCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.TokenId))
        {
            return null;
        }

        // 源端捕获 NotLoginException 后仍返回成功：会话已失效时视为幂等成功
        await tokenService.RevokeAsync(command.TokenId, ct);
        return null;
    }
}

/// <summary>强退自身设备 Handler（源 remove：令牌必须属于当前登录账号）</summary>
public sealed class RemoveSelfOnlineCommandHandler(ITokenService tokenService, ICurrentUser currentUser)
    : ICommandHandler<RemoveSelfOnlineCommand, object?>
{
    public async ValueTask<object?> Handle(RemoveSelfOnlineCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.TokenId))
        {
            return null;
        }

        var session = await tokenService.LoadSessionAsync(command.TokenId, ct);
        if (session is null)
        {
            return null;
        }
        if (currentUser.UserId is { } currentId && session.UserId != currentId)
        {
            throw new NotLoginException();
        }

        await tokenService.RevokeAsync(command.TokenId, ct);
        return null;
    }
}
