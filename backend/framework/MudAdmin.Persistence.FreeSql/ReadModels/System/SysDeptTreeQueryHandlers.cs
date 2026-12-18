using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 部门下拉 Handler：仅正常状态，deptIds 可选，按祖级/排序升序
/// 源端复用 selectDeptList（带 @DataPermission）故同样叠加部门数据权限。
/// </summary>
public sealed class GetSysDeptOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptOptionsQuery, IReadOnlyList<SysDeptVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptVo>> Handle(GetSysDeptOptionsQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysDept>().Where(a => a.Status == SystemConstants.Normal);
        if (query.DeptIds is { Length: > 0 } deptIds)
        {
            select = select.Where(a => deptIds.Contains(a.DeptId));
        }

        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId,
            "system:dept:list", cancellationToken);

        var rows = await select
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.DeptId)
            .ToListAsync(cancellationToken);

        return rows.Select(SysDeptQueries.Map).ToList();
    }
}

/// <summary>
/// 部门下拉树 Handler
/// 先按条件查列表（含数据权限），再构建多根树（源 buildMultiRoot：父节点不在结果集中的节点作为根）。
/// </summary>
public sealed class GetSysDeptTreeQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptTreeQuery, IReadOnlyList<SysDeptTreeVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptTreeVo>> Handle(GetSysDeptTreeQuery query, CancellationToken cancellationToken)
    {
        var depts = await SysDeptQueries.Query(fsql, currentUser, dataScope, query.DeptId, query.ParentId,
            query.DeptName, query.DeptCategory, query.Status, query.BelongDeptId, null, null, null, cancellationToken);
        return SysDeptQueries.BuildTree(depts);
    }
}
