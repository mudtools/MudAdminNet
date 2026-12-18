using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 个人中心信息 Handler
/// 忽略数据权限读取本人资料，并附角色组/岗位组（角色名、岗位名逗号拼接）。
/// </summary>
public sealed class GetSysUserProfileQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysUserProfileQuery, SysProfileVo>
{
    public async ValueTask<SysProfileVo> Handle(GetSysUserProfileQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, userId, cancellationToken)
                   ?? throw new ServiceException("用户不存在");

        var roles = await UserQueries.LoadRolesByUserAsync(fsql, userId, cancellationToken);
        var postNames = await fsql.Select<SysPost, SysUserPost>()
            .LeftJoin((p, up) => p.PostId == up.PostId)
            .Where((p, up) => up.UserId == userId)
            .OrderBy((p, up) => p.PostSort)
            .ToListAsync((p, up) => p.PostName, cancellationToken);

        return new SysProfileVo
        {
            User = new SysProfileUserVo
            {
                UserId = user.UserId,
                DeptId = user.DeptId,
                UserName = user.UserName,
                NickName = user.NickName,
                UserType = user.UserType,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Gender = user.Gender,
                Avatar = user.Avatar,
                LoginIp = user.LoginIp,
                LoginDate = user.LoginDate
                // DeptName 由 [Translation] 按 DeptId 回填，此处不再做无效的中转赋值
            },
            RoleGroup = string.Join(',', roles.Select(r => r.RoleName)),
            PostGroup = string.Join(',', postNames)
        };
    }
}
