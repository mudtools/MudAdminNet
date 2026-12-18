using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>用户分页 Handler</summary>
public sealed class GetSysUserPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserPageQuery query, CancellationToken cancellationToken)
    {
        var criteria = new UserPageCriteria(UserName: query.UserName, NickName: query.NickName,
            Status: query.Status, PhoneNumber: query.PhoneNumber, Keyword: query.Keyword,
            UserId: query.UserId, BeginTime: query.BeginTime, EndTime: query.EndTime, DeptId: query.DeptId,
            UserIds: UserQueries.ParseIds(query.UserIds), ExcludeUserIds: UserQueries.ParseIds(query.ExcludeUserIds));
        var select = await SysUserFilterAssembler.ApplyAsync(new ReadScope(fsql, currentUser, dataScope), criteria, cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.UserId);
        foreach (var order in OrderByMapper.Map<SysUser>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(SysUserProjection.ToVo, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>
/// 用户详情 Handler
/// 数据范围校验 → 用户 + 已授角色ID + 正常角色列表（非超管目标剔除超管角色）+ 部门岗位与岗位ID。
/// </summary>
public sealed class GetSysUserQueryHandler(
    IFreeSql fsql,
    ISysUserRepository repository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserQuery, SysUserInfoVo>
{
    public async ValueTask<SysUserInfoVo> Handle(GetSysUserQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(query.UserId, cancellationToken))
        {
            throw new ServiceException("没有权限访问用户数据！");
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, query.UserId, cancellationToken);
        var info = new SysUserInfoVo { User = user };
        if (user is null)
        {
            return info;
        }

        // 用户自身角色（源 selectUserById → selectRolesByUserId，无数据权限过滤）
        user.Roles = await UserQueries.LoadRolesByUserAsync(fsql, query.UserId, cancellationToken);
        info.RoleIds = user.Roles.Select(r => r.RoleId).ToList();
        // 可授权角色列表（源 selectRoleList(status=正常)，带数据权限）
        info.Roles = await UserQueries.LoadAllRolesAsync(new ReadScope(fsql, currentUser, dataScope), query.UserId,
            cancellationToken);

        if (user.DeptId is { } deptId)
        {
            var postSelect = fsql.Select<SysPost>().Where(a => a.DeptId == deptId);
            postSelect = await postSelect.ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.DeptId, a => a.CreateBy, "system:post:list", cancellationToken);
            info.Posts = await postSelect.OrderBy(a => a.PostSort).ToListAsync(a => new SysPostVo
            {
                PostId = a.PostId,
                DeptId = a.DeptId,
                PostCode = a.PostCode,
                PostName = a.PostName,
                PostCategory = a.PostCategory,
                PostSort = a.PostSort,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

            info.PostIds = (await UserQueries.LoadPostIdsAsync(fsql, query.UserId, cancellationToken)).ToList();
        }

        return info;
    }
}
