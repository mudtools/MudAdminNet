using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 导出实现：复用各模块分页 Handler（PageQuery 默认 PageSize=int.MaxValue 即查全部），
// 因此数据权限、默认排序、筛选语义与列表完全一致；此处仅做 VO → 导出模型投影。

/// <summary>角色导出 Handler</summary>
public sealed class GetSysRoleExportQueryHandler(GetSysRolePageQueryHandler inner)
    : IQueryHandler<GetSysRoleExportQuery, IReadOnlyList<SysRoleExportVo>>
{
    public async ValueTask<IReadOnlyList<SysRoleExportVo>> Handle(GetSysRoleExportQuery query, CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysRolePageQuery(new PageQuery(), query.RoleId, query.RoleName,
            query.RoleKey, query.Status, query.BeginTime, query.EndTime, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysRoleExportVo
        {
            RoleId = a.RoleId,
            RoleName = a.RoleName,
            RoleKey = a.RoleKey,
            RoleSort = a.RoleSort,
            DataScope = a.DataScope,
            Status = a.Status,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>岗位导出 Handler</summary>
public sealed class GetSysPostExportQueryHandler(GetSysPostPageQueryHandler inner)
    : IQueryHandler<GetSysPostExportQuery, IReadOnlyList<SysPostExportVo>>
{
    public async ValueTask<IReadOnlyList<SysPostExportVo>> Handle(GetSysPostExportQuery query, CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysPostPageQuery(new PageQuery(), query.PostCode, query.PostCategory,
            query.PostName, query.Status, query.DeptId, query.BelongDeptId, query.BeginTime, query.EndTime,
            query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysPostExportVo
        {
            PostId = a.PostId,
            PostCode = a.PostCode,
            PostName = a.PostName,
            PostCategory = a.PostCategory,
            PostSort = a.PostSort,
            Status = a.Status,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>参数配置导出 Handler</summary>
public sealed class GetSysConfigExportQueryHandler(GetSysConfigPageQueryHandler inner)
    : IQueryHandler<GetSysConfigExportQuery, IReadOnlyList<SysConfigExportVo>>
{
    public async ValueTask<IReadOnlyList<SysConfigExportVo>> Handle(GetSysConfigExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysConfigPageQuery(new PageQuery(), query.ConfigName,
            query.ConfigType, query.ConfigKey, query.BeginTime, query.EndTime, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysConfigExportVo
        {
            ConfigId = a.ConfigId,
            ConfigName = a.ConfigName,
            ConfigKey = a.ConfigKey,
            ConfigValue = a.ConfigValue,
            ConfigType = a.ConfigType,
            Remark = a.Remark,
            CreateTime = a.CreateTime
        }).ToList();
    }
}
