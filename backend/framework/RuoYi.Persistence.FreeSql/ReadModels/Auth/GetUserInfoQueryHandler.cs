using FreeSql;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Dtos.Auth;
using RuoYi.Application.Auth;
using RuoYi.Persistence.FreeSql.ReadModels.System;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Persistence.FreeSql.ReadModels.Auth;

/// <summary>
/// 用户信息 Handler（读侧，对应源 GET /system/user/getInfo）：
/// currentUser 提供角色/权限集合（LoginUser 会话），user 明细走读模型（源 selectUserById，忽略数据权限）。
/// </summary>
public sealed class GetUserInfoQueryHandler(ICurrentUser currentUser, IFreeSql fsql)
    : IQueryHandler<GetUserInfoQuery, UserInfoVo>
{
    public async ValueTask<UserInfoVo> Handle(GetUserInfoQuery query, CancellationToken ct)
    {
        var loginUser = currentUser.LoginUser ?? throw new NotLoginException();
        if (loginUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, userId, ct)
                   ?? throw new ServiceException("没有权限访问用户数据!");
        user.Roles = await UserQueries.LoadRolesByUserAsync(fsql, userId, ct);

        return new UserInfoVo
        {
            User = user,
            Roles = loginUser.RolePermission.ToList(),
            Permissions = loginUser.MenuPermission.ToList()
        };
    }
}
