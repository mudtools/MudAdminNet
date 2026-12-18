using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>用户下拉 Handler（仅正常状态，userIds/deptId 可选）</summary>
public sealed class GetSysUserOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserOptionsQuery, IReadOnlyList<SysUserVo>>
{
    public async ValueTask<IReadOnlyList<SysUserVo>> Handle(GetSysUserOptionsQuery query, CancellationToken cancellationToken)
    {
        var criteria = new UserPageCriteria(Status: SystemConstants.Normal, ExactDeptId: query.DeptId,
            UserIds: query.UserIds);
        var select = await SysUserFilterAssembler.ApplyAsync(new ReadScope(fsql, currentUser, dataScope), criteria, cancellationToken);

        return await select.OrderBy(a => a.UserId).ToListAsync(SysUserProjection.ToVo, cancellationToken);
    }
}

/// <summary>按部门查询用户 Handler</summary>
public sealed class GetSysUserListByDeptQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserListByDeptQuery, IReadOnlyList<SysUserVo>>
{
    public async ValueTask<IReadOnlyList<SysUserVo>> Handle(GetSysUserListByDeptQuery query, CancellationToken cancellationToken)
    {
        var criteria = new UserPageCriteria(ExactDeptId: query.DeptId);
        var select = await SysUserFilterAssembler.ApplyAsync(new ReadScope(fsql, currentUser, dataScope), criteria, cancellationToken);

        return await select.OrderBy(a => a.UserId).ToListAsync(SysUserProjection.ToVo, cancellationToken);
    }
}
