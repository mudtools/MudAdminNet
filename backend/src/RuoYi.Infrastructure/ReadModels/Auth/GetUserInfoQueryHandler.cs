using Mediator;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Application.Auth;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.ReadModels.Auth;

/// <summary>
/// 用户信息 Handler（读侧）：从当前会话上下文取 LoginUser（源端 getInfo 语义：角色集合与权限集合）。
/// 不触库，但仍归属读模型层，保持"Application 无 IQueryHandler"的单一规则。
/// </summary>
public sealed class GetUserInfoQueryHandler(ICurrentUser currentUser) : IQueryHandler<GetUserInfoQuery, UserInfoVo>
{
    public ValueTask<UserInfoVo> Handle(GetUserInfoQuery query, CancellationToken ct)
    {
        var loginUser = currentUser.LoginUser ?? throw new NotLoginException();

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
