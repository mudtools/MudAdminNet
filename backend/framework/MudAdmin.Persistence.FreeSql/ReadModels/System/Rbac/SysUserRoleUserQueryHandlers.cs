using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>用户授权角色回显 Handler（用户 + 带 flag 的全部正常角色）</summary>
public sealed class GetSysUserAuthRoleQueryHandler(
    IFreeSql fsql,
    ISysUserRepository repository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserAuthRoleQuery, SysUserInfoVo>
{
    public async ValueTask<SysUserInfoVo> Handle(GetSysUserAuthRoleQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(query.UserId, cancellationToken))
        {
            throw new ServiceException("没有权限访问用户数据！");
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, query.UserId, cancellationToken);
        var roleIds = (await UserQueries.LoadRoleIdsAsync(fsql, query.UserId, cancellationToken)).ToHashSet();
        var roles = await UserQueries.LoadAllRolesAsync(new ReadScope(fsql, currentUser, dataScope), query.UserId,
            cancellationToken);

        foreach (var role in roles)
        {
            role.Flag = roleIds.Contains(role.RoleId);
        }

        return new SysUserInfoVo { User = user, RoleIds = roleIds.ToList(), Roles = roles };
    }
}

/// <summary>角色已分配用户列表 Handler</summary>
public sealed class GetSysUserAllocatedPageQueryHandler(
    IFreeSql fsql,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserAllocatedPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserAllocatedPageQuery query, CancellationToken cancellationToken)
    {
        var userIds = query.RoleId.HasValue
            ? await userReader.GetUserIdsByRoleAsync(query.RoleId.Value, cancellationToken)
            : [];
        return await UserQueries.PageAssignedAsync(new ReadScope(fsql, currentUser, dataScope),
            new UserPageCriteria(Page: query.Page, UserName: query.UserName, NickName: query.NickName,
                Status: query.Status, PhoneNumber: query.PhoneNumber, Keyword: query.Keyword,
                RestrictedUserIds: userIds,
                Mode: query.RoleId.HasValue ? UserRestrictMode.Include : UserRestrictMode.All),
            cancellationToken);
    }
}

/// <summary>角色未分配用户列表 Handler</summary>
public sealed class GetSysUserUnallocatedPageQueryHandler(
    IFreeSql fsql,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserUnallocatedPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserUnallocatedPageQuery query, CancellationToken cancellationToken)
    {
        var assigned = query.RoleId.HasValue
            ? await userReader.GetUserIdsByRoleAsync(query.RoleId.Value, cancellationToken)
            : [];
        return await UserQueries.PageAssignedAsync(new ReadScope(fsql, currentUser, dataScope),
            new UserPageCriteria(Page: query.Page, UserName: query.UserName, NickName: query.NickName,
                Status: query.Status, PhoneNumber: query.PhoneNumber, Keyword: query.Keyword,
                RestrictedUserIds: assigned,
                Mode: query.RoleId.HasValue ? UserRestrictMode.Exclude : UserRestrictMode.All),
            cancellationToken);
    }
}
