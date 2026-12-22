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

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>
/// 角色分页 Handler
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
            .ToListAsync(cancellationToken);

        var vos = rows.Select(SysRoleQueries.Map).ToList();
        await SysRoleDomainProjection.FillAsync(fsql, vos, cancellationToken);
        return PageResult.Build(vos, total);
    }
}

/// <summary>
/// 角色详情 Handler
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

        var vo = SysRoleQueries.Map(entity);
        // 编辑/权限表单回传做强 CAS 的期望版本
        vo.Version = entity.Version;
        await SysRoleDomainProjection.FillAsync(fsql, [vo], cancellationToken);
        return vo;
    }
}

/// <summary>
/// 角色下拉 Handler（仅正常状态，roleIds 可选，含数据权限；非超管主体不可见超管角色）。
/// </summary>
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

        var rows = await select
            .OrderBy(a => a.RoleSort)
            .OrderBy(a => a.CreateTime)
            .ToListAsync(cancellationToken);
        var roles = rows.Select(SysRoleQueries.Map).ToList();
        return UserQueries.FilterGrantableRoles(roles, currentUser.IsAdmin);
    }
}
