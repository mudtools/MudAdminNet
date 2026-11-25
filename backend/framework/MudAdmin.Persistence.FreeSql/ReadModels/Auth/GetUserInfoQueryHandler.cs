using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Application.Auth;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Auth;

/// <summary>
/// 用户信息 Handler（读侧，对应源 GET /system/user/getInfo）：
/// currentUser 提供角色/权限集合（LoginUser 会话），user 明细走读模型（源 selectUserById，忽略数据权限）。
/// </summary>
public sealed class GetUserInfoQueryHandler(ICurrentUser currentUser, IFreeSql fsql)
    : IQueryHandler<GetUserInfoQuery, UserInfoVo>
{
    public async ValueTask<UserInfoVo> Handle(GetUserInfoQuery query, CancellationToken cancellationToken)
    {
        var loginUser = currentUser.LoginUser ?? throw new NotLoginException();
        if (loginUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, userId, cancellationToken)
                   ?? throw new ServiceException("没有权限访问用户数据!");
        user.Roles = await UserQueries.LoadRolesByUserAsync(fsql, userId, cancellationToken);

        return new UserInfoVo
        {
            User = user,
            Roles = loginUser.RolePermission.ToList(),
            Permissions = loginUser.MenuPermission.ToList()
        };
    }
}
