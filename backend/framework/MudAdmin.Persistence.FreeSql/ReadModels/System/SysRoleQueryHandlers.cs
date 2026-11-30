using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>
/// 角色分页 Handler（对应源 selectPageRoleList）：
/// roleId 等值、名称/权限字符模糊、状态等值、创建时间区间；默认 role_sort/create_time 升序 + 前端排序列；
/// 数据权限 create_dept + create_by（与源 @DataPermission 一致）。
/// </summary>
public sealed class GetSysRolePageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysRolePageQuery, PageResult<SysRoleVo>>
{
    public async ValueTask<PageResult<SysRoleVo>> Handle(GetSysRolePageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysRole>()
            .WhereIf(query.RoleId.HasValue, a => a.RoleId == query.RoleId)
            .WhereIf(!string.IsNullOrEmpty(query.RoleName), a => a.RoleName.Contains(query.RoleName!))
            .WhereIf(!string.IsNullOrEmpty(query.RoleKey), a => a.RoleKey.Contains(query.RoleKey!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.RoleName.Contains(query.Keyword!) ||
                a.RoleKey.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, "system:role:list", cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.RoleSort).OrderBy(a => a.CreateTime);
        foreach (var order in OrderByMapper.Map<SysRole>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysRoleVo
            {
                RoleId = a.RoleId,
                RoleName = a.RoleName,
                RoleKey = a.RoleKey,
                RoleSort = a.RoleSort,
                DataScope = a.DataScope,
                MenuCheckStrictly = a.MenuCheckStrictly,
                DeptCheckStrictly = a.DeptCheckStrictly,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        await SysRoleDomainProjection.FillAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }
}

/// <summary>
/// 角色"已授权端"投影（menu-permission-tri-client-plan B7）：
/// 单次聚合查询按 roleId 分组，避免逐行查询造成 N+1。域真相源为 sys_menu.domain。
/// </summary>
internal static class SysRoleDomainProjection
{
    public static async Task FillAsync(IFreeSql fsql, IReadOnlyList<SysRoleVo> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var roleIds = rows.Select(row => row.RoleId).ToArray();
        var links = await fsql.Select<SysRoleMenu, SysMenu>()
            .Where((rm, m) => rm.MenuId == m.MenuId && roleIds.Contains(rm.RoleId))
            .ToListAsync((rm, m) => new { rm.RoleId, m.Domain }, ct);
        if (links.Count == 0)
        {
            return;
        }

        var byRole = links
            .GroupBy(link => link.RoleId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<string>)group.Select(link => link.Domain).Distinct().Order().ToList());
        foreach (var row in rows)
        {
            if (byRole.TryGetValue(row.RoleId, out var domains))
            {
                row.AuthorizedDomains = domains;
            }
        }
    }
}

/// <summary>
/// 角色详情 Handler（对应源 selectRoleById + checkRoleDataScope）：
/// 仓储加载自带数据权限，不可见等价于不存在。
/// </summary>
public sealed class GetSysRoleQueryHandler(ISysRoleRepository repository, IFreeSql fsql)
    : IQueryHandler<GetSysRoleQuery, SysRoleVo?>
{
    public async ValueTask<SysRoleVo?> Handle(GetSysRoleQuery query, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.RoleId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = new SysRoleVo
        {
            RoleId = entity.RoleId,
            RoleName = entity.RoleName,
            RoleKey = entity.RoleKey,
            RoleSort = entity.RoleSort,
            DataScope = entity.DataScope,
            MenuCheckStrictly = entity.MenuCheckStrictly,
            DeptCheckStrictly = entity.DeptCheckStrictly,
            Status = entity.Status,
            Remark = entity.Remark,
            CreateTime = entity.CreateTime,
            // W8：编辑/权限表单回传做强 CAS 的期望版本
            Version = entity.Version
        };
        await SysRoleDomainProjection.FillAsync(fsql, [vo], cancellationToken);
        return vo;
    }
}

/// <summary>角色下拉 Handler（对应源 selectRoleByIds：仅正常状态，roleIds 可选，含数据权限）</summary>
public sealed class GetSysRoleOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysRoleOptionsQuery, IReadOnlyList<SysRoleVo>>
{
    public async ValueTask<IReadOnlyList<SysRoleVo>> Handle(GetSysRoleOptionsQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysRole>().Where(a => a.Status == SystemConstants.Normal);
        if (query.RoleIds is { Length: > 0 } roleIds)
        {
            select = select.Where(a => roleIds.Contains(a.RoleId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, "system:role:list", cancellationToken);

        return await select
            .OrderBy(a => a.RoleSort)
            .OrderBy(a => a.CreateTime)
            .ToListAsync(a => new SysRoleVo
            {
                RoleId = a.RoleId,
                RoleName = a.RoleName,
                RoleKey = a.RoleKey,
                RoleSort = a.RoleSort,
                DataScope = a.DataScope,
                MenuCheckStrictly = a.MenuCheckStrictly,
                DeptCheckStrictly = a.DeptCheckStrictly,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
    }
}

/// <summary>
/// 角色部门树 Handler（对应源 roleDeptTreeselect）：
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
