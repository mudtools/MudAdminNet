using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 导出实现：复用各模块分页 Handler（PageQuery 默认 PageSize=int.MaxValue 即查全部），
// 因此数据权限、默认排序、筛选语义与列表完全一致；导出列由响应 Vo 上的 [ExcelColumn] 声明。
/// <summary>角色导出 Handler</summary>
public sealed class GetSysRoleExportQueryHandler(GetSysRolePageQueryHandler inner)
    : IQueryHandler<GetSysRoleExportQuery, IReadOnlyList<SysRoleVo>>
{
    public async ValueTask<IReadOnlyList<SysRoleVo>> Handle(GetSysRoleExportQuery query, CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysRolePageQuery(new PageQuery(), query.RoleId, query.RoleName,
            query.RoleKey, query.Status, query.BeginTime, query.EndTime, query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>岗位导出 Handler</summary>
public sealed class GetSysPostExportQueryHandler(GetSysPostPageQueryHandler inner)
    : IQueryHandler<GetSysPostExportQuery, IReadOnlyList<SysPostVo>>
{
    public async ValueTask<IReadOnlyList<SysPostVo>> Handle(GetSysPostExportQuery query, CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysPostPageQuery(new PageQuery(), query.PostCode, query.PostCategory,
            query.PostName, query.Status, query.DeptId, query.BelongDeptId, query.BeginTime, query.EndTime,
            query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>参数配置导出 Handler</summary>
public sealed class GetSysConfigExportQueryHandler(GetSysConfigPageQueryHandler inner)
    : IQueryHandler<GetSysConfigExportQuery, IReadOnlyList<SysConfigVo>>
{
    public async ValueTask<IReadOnlyList<SysConfigVo>> Handle(GetSysConfigExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysConfigPageQuery(new PageQuery(), query.ConfigName,
            query.ConfigType, query.ConfigKey, query.BeginTime, query.EndTime, query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}
