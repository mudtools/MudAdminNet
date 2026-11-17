using Mediator;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;
using RuoYi.SharedKernel.Exceptions;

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
/// 登出 Handler：删除 Redis 会话即即时失效（源端 logout 语义），同时清理 refresh_token 映射。
/// </summary>
public sealed class LogoutCommandHandler(ITokenService tokenService)
    : ICommandHandler<LogoutCommand, bool>
{
    public async ValueTask<bool> Handle(LogoutCommand command, CancellationToken ct)
    {
        var token = command.Token;
        if (string.IsNullOrEmpty(token))
        {
            return true; // 无令牌视为已登出（源端幂等）
        }

        var loginUser = await tokenService.LoadSessionAsync(token, ct);
        if (loginUser is null)
        {
            return true;
        }

        await tokenService.RemoveSessionAsync(token, ct);

        // 清空 refresh 凭证（无法反查时忽略）
        if (!string.IsNullOrEmpty(loginUser.Token))
        {
            await tokenService.RemoveSessionAsync(loginUser.Token, ct);
        }
        return true;
    }
}

/// <summary>当前用户信息查询（对应源 GET /system/user/getInfo：user/roles/permissions）</summary>
public sealed record GetUserInfoQuery : IQuery<UserInfoVo>;

/// <summary>
/// 用户信息 Handler：从 Redis 会话取 LoginUser（源端 getInfo 语义：角色集合与权限集合）。
/// </summary>
public sealed class GetUserInfoQueryHandler : IQueryHandler<GetUserInfoQuery, UserInfoVo>
{
    public ValueTask<UserInfoVo> Handle(GetUserInfoQuery query, CancellationToken ct)
    {
        var loginUser = RuoYi.Api.Contracts.Context.CurrentUserContext.LoginUser
                        ?? throw new NotLoginException();

        var vo = new UserInfoVo
        {
            User = new
            {
                userId = loginUser.UserId,
                userName = loginUser.Username,
                nickName = loginUser.Nickname,
                deptId = loginUser.DeptId,
                deptName = loginUser.DeptName
            },
            Roles = loginUser.RolePermission.ToList(),
            Permissions = loginUser.MenuPermission.ToList()
        };
        return ValueTask.FromResult(vo);
    }
}