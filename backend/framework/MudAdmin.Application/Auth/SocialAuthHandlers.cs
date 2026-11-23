using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.Auth;

/// <summary>第三方绑定跳转地址查询（对应源 GET /auth/binding/{source}；Handler 见 Infrastructure.ReadModels.Auth）</summary>
public sealed record GetSocialBindingUrlQuery(string Source) : IQuery<string>;

/// <summary>社交回调绑定命令（对应源 POST /auth/social/callback；需登录）</summary>
public sealed record SocialCallbackCommand(LoginBody Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>取消社交账号授权命令（对应源 DELETE /auth/unlock/{socialId}；需登录）</summary>
public sealed record SocialUnbindCommand(long SocialId) : ICommand<object?>;

/// <summary>
/// 社交回调绑定 Handler（对应源 AuthController.socialCallback → SysLoginService.socialRegister）：
/// 1) 须已登录（源 StpUtil.checkLogin）；2) OAuth 握手取授权用户；3) authId 全局唯一（已被绑定报错）；
/// 4) 当前用户在该平台已绑定则更新，否则新增（源 insertByBo / updateByBo）。
/// 并发去重：源端 @Lock4j 分布式锁；当前骨架以"先查后写"兜底，正式接入时叠加锁/唯一索引。
/// </summary>
public sealed class SocialCallbackCommandHandler(
    ISocialAuthProvider socialProvider,
    ISysSocialRepository socialRepository,
    ICurrentUser currentUser) : ICommandHandler<SocialCallbackCommand, object?>
{
    public async ValueTask<object?> Handle(SocialCallbackCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException("未登录或登录已过期");
        }

        var body = command.Body;
        var source = body.Source?.Trim();
        var code = body.SocialCode?.Trim();
        var state = body.SocialState?.Trim();
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
        {
            throw new ServiceException("第三方绑定参数缺失");
        }

        // OAuth 握手（state 校验在提供方内完成，一次性消费）
        var authUser = await socialProvider.AuthenticateAsync(source, code, state, cancellationToken);

        // authId = 平台 + 平台唯一id（源端拼接规则）
        var authId = source + authUser.Uuid;
        var bound = await socialRepository.GetByAuthIdAsync(authId, cancellationToken);
        if (bound is not null)
        {
            throw new ServiceException("此三方账号已经被绑定!");
        }

        // 查询当前用户是否已绑定该平台：未绑定新增，已绑定则更新账号信息（源 socialRegister 语义）
        var existing = await socialRepository.GetByUserIdAndSourceAsync(userId, source, cancellationToken);
        if (existing is null)
        {
            await socialRepository.AddAsync(ToEntity(authUser, userId, authId), cancellationToken);
        }
        else
        {
            existing.UserName = authUser.UserName ?? existing.UserName;
            existing.NickName = authUser.NickName;
            existing.Email = authUser.Email;
            existing.Avatar = authUser.Avatar;
            existing.AuthId = authId;
            existing.OpenId = authUser.OpenId ?? authUser.Uuid;
            existing.AccessToken = authUser.AccessToken ?? existing.AccessToken;
            existing.ExpireIn = authUser.ExpireIn;
            existing.RefreshToken = authUser.RefreshToken;
            existing.UnionId = authUser.UnionId;
            existing.Scope = authUser.Scope;
            existing.TokenType = authUser.TokenType;
            existing.IdToken = authUser.IdToken;
            existing.Code = authUser.Code;
            await socialRepository.UpdateAsync(existing, cancellationToken);
        }

        return null;
    }

    private static SysSocial ToEntity(SocialAuthUser authUser, long userId, string authId) => new()
    {
        UserId = userId,
        AuthId = authId,
        Source = authUser.Source,
        OpenId = authUser.OpenId ?? authUser.Uuid,
        UserName = authUser.UserName ?? string.Empty,
        NickName = authUser.NickName,
        Email = authUser.Email,
        Avatar = authUser.Avatar,
        AccessToken = authUser.AccessToken ?? string.Empty,
        ExpireIn = authUser.ExpireIn,
        RefreshToken = authUser.RefreshToken,
        UnionId = authUser.UnionId,
        Scope = authUser.Scope,
        TokenType = authUser.TokenType,
        IdToken = authUser.IdToken,
        Code = authUser.Code
    };
}

/// <summary>取消授权 Handler（源 deleteWithValidById：仅删除当前登录用户自己的绑定记录）</summary>
public sealed class SocialUnbindCommandHandler(
    ISysSocialRepository socialRepository,
    ICurrentUser currentUser) : ICommandHandler<SocialUnbindCommand, object?>
{
    public async ValueTask<object?> Handle(SocialUnbindCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException("未登录或登录已过期");
        }

        var ok = await socialRepository.DeleteAsync(command.SocialId, userId, cancellationToken);
        if (!ok)
        {
            throw new ServiceException("取消授权失败");
        }
        return null;
    }
}