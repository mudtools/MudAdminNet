using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Monitor;

/// <summary>强制指定账号下线（对应源 DELETE /monitor/online/{tokenId}；按令牌定位账号，会话不存在时静默成功）</summary>
public sealed record ForceLogoutCommand(string TokenId) : ICommand<object?>;

/// <summary>
/// 强退当前账号下指定设备（对应源 DELETE /monitor/online/myself/{tokenId}）。
/// 撤销当前会话自身会被拒绝（业务错误「不能撤销当前设备」），其余设备照常撤销。
/// </summary>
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

/// <summary>强退自身设备 Handler（源 remove：令牌必须属于当前登录账号；撤销当前会话自身一律拒绝）</summary>
public sealed class RemoveSelfOnlineCommandHandler(
    ITokenService tokenService,
    IUserSessionManager sessionManager,
    ICurrentUser currentUser)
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

        // 撤销自身会话保护：按设备撤销会把当前设备上的所有令牌（含本请求）一起清掉，
        // 用户会把自己踢下线且无法再登录回来；口径与在线列表 isCurrent 完全一致。
        if (OnlineDeviceSignature.IsCurrent(command.TokenId, session, currentUser.LoginUser))
        {
            throw new ServiceException("不能撤销当前设备");
        }

        if (!string.IsNullOrWhiteSpace(session.DeviceId))
        {
            await sessionManager.RevokeByDeviceAsync(currentId, session.DeviceId,
                TimeSpan.FromSeconds(TokenConstants.RefreshTokenExpireSeconds), cancellationToken);
        }
        else
        {
            await sessionManager.RevokeByTokenAsync(command.TokenId, cancellationToken);
        }
        return null;
    }
}