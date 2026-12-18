using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 角色部门树 Handler
/// checkedKeys 取角色自定义数据权限部门（角色停用则视为空；deptCheckStrictly=true 时剔除作为父节点的中间部门），
/// depts 取部门下拉树（含部门数据权限）。
/// </summary>
public sealed class GetSysRoleDeptTreeQueryHandler(
    IFreeSql fsql,
    ISysRoleRepository repository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysRoleDeptTreeQuery, SysRoleDeptTreeVo>
{
    public async ValueTask<SysRoleDeptTreeVo> Handle(GetSysRoleDeptTreeQuery query, CancellationToken cancellationToken)
    {
        var role = await repository.GetAsync(query.RoleId, cancellationToken);

        var checkedKeys = new List<long>();
        if (role is { Status: SystemConstants.Normal })
        {
            var deptIds = await repository.GetDeptIdsAsync(query.RoleId, cancellationToken);
            if (deptIds.Count > 0)
            {
                var rows = await fsql.Select<SysDept>()
                    .Where(a => deptIds.Contains(a.DeptId))
                    .OrderBy(a => a.ParentId)
                    .OrderBy(a => a.OrderNum)
                    .ToListAsync(a => new { a.DeptId, a.ParentId }, cancellationToken);

                var parentIds = role.DeptCheckStrictly == true
                    ? rows.Select(r => r.ParentId).ToHashSet()
                    : [];

                checkedKeys = rows
                    .Select(r => r.DeptId)
                    .Where(id => !parentIds.Contains(id))
                    .ToList();
            }
        }

        var depts = await SysDeptQueries.Query(fsql, currentUser, dataScope, null, null, null, null, null, null,
            null, null, null, cancellationToken);

        return new SysRoleDeptTreeVo
        {
            CheckedKeys = checkedKeys,
            Depts = SysDeptQueries.BuildTree(depts)
        };
    }
}
