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

/// <summary>字典类型导出 Handler</summary>
public sealed class GetSysDictTypeExportQueryHandler(GetSysDictTypePageQueryHandler inner)
    : IQueryHandler<GetSysDictTypeExportQuery, IReadOnlyList<SysDictTypeExportVo>>
{
    public async ValueTask<IReadOnlyList<SysDictTypeExportVo>> Handle(GetSysDictTypeExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictTypePageQuery(new PageQuery(), query.DictName, query.DictType,
            query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysDictTypeExportVo
        {
            DictId = a.DictId,
            DictName = a.DictName,
            DictType = a.DictType,
            Remark = a.Remark,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>字典数据导出 Handler</summary>
public sealed class GetSysDictDataExportQueryHandler(GetSysDictDataPageQueryHandler inner)
    : IQueryHandler<GetSysDictDataExportQuery, IReadOnlyList<SysDictDataExportVo>>
{
    public async ValueTask<IReadOnlyList<SysDictDataExportVo>> Handle(GetSysDictDataExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictDataPageQuery(new PageQuery(), query.DictSort, query.DictLabel,
            query.DictType, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysDictDataExportVo
        {
            DictCode = a.DictCode,
            DictSort = a.DictSort,
            DictLabel = a.DictLabel,
            DictValue = a.DictValue,
            DictType = a.DictType,
            Remark = a.Remark,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>客户端导出 Handler</summary>
public sealed class GetSysClientExportQueryHandler(GetSysClientPageQueryHandler inner)
    : IQueryHandler<GetSysClientExportQuery, IReadOnlyList<SysClientExportVo>>
{
    public async ValueTask<IReadOnlyList<SysClientExportVo>> Handle(GetSysClientExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysClientPageQuery(new PageQuery(), query.ClientId, query.ClientKey,
            query.DeviceType, query.Status, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysClientExportVo
        {
            Id = a.Id,
            ClientId = a.ClientId,
            ClientKey = a.ClientKey,
            ClientSecret = a.ClientSecret,
            GrantType = a.GrantType,
            DeviceType = a.DeviceType,
            AccessPath = a.AccessPath,
            IpWhitelist = a.IpWhitelist,
            ActiveTimeout = a.ActiveTimeout,
            Timeout = a.Timeout,
            Status = a.Status
        }).ToList();
    }
}

/// <summary>操作日志导出 Handler</summary>
public sealed class GetSysOperLogExportQueryHandler(GetSysOperLogPageQueryHandler inner)
    : IQueryHandler<GetSysOperLogExportQuery, IReadOnlyList<SysOperLogExportVo>>
{
    public async ValueTask<IReadOnlyList<SysOperLogExportVo>> Handle(GetSysOperLogExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysOperLogPageQuery(new PageQuery(), query.Title,
            query.BusinessType, query.BusinessTypes, query.OperName, query.OperIp, query.Status,
            query.BeginTime, query.EndTime, query.Keyword, query.Action, query.TraceId), cancellationToken);

        return page.Rows.Select(a => new SysOperLogExportVo
        {
            OperId = a.OperId,
            Title = a.Title,
            BusinessType = a.BusinessType,
            RequestMethod = a.RequestMethod,
            Method = a.Method,
            OperName = a.OperName,
            DeptName = a.DeptName,
            OperUrl = a.OperUrl,
            OperLocation = a.OperLocation,
            OperParam = a.OperParam,
            JsonResult = a.JsonResult,
            Status = a.Status,
            ErrorMsg = a.ErrorMsg,
            OperTime = a.OperTime,
            CostTime = a.CostTime,
            Action = a.Action,
            Target = string.IsNullOrEmpty(a.TargetType)
                ? a.TargetId
                : string.IsNullOrEmpty(a.TargetId) ? a.TargetType : $"{a.TargetType}:{a.TargetId}",
            TraceId = a.TraceId
        }).ToList();
    }
}

/// <summary>登录日志导出 Handler</summary>
public sealed class GetSysLoginInfoExportQueryHandler(GetSysLoginInfoPageQueryHandler inner)
    : IQueryHandler<GetSysLoginInfoExportQuery, IReadOnlyList<SysLoginInfoExportVo>>
{
    public async ValueTask<IReadOnlyList<SysLoginInfoExportVo>> Handle(GetSysLoginInfoExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysLoginInfoPageQuery(new PageQuery(), query.UserName,
            query.ClientKey, query.DeviceType, query.Ipaddr, query.Status, query.BeginTime, query.EndTime,
            query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysLoginInfoExportVo
        {
            InfoId = a.InfoId,
            UserName = a.UserName,
            ClientKey = a.ClientKey,
            DeviceType = a.DeviceType,
            Status = a.Status,
            Ipaddr = a.Ipaddr,
            LoginLocation = a.LoginLocation,
            Browser = a.Browser,
            Os = a.Os,
            Msg = a.Msg,
            LoginTime = a.LoginTime
        }).ToList();
    }
}

/// <summary>公告导出 Handler</summary>
public sealed class GetSysNoticeExportQueryHandler(GetSysNoticePageQueryHandler inner)
    : IQueryHandler<GetSysNoticeExportQuery, IReadOnlyList<SysNoticeExportVo>>
{
    public async ValueTask<IReadOnlyList<SysNoticeExportVo>> Handle(GetSysNoticeExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysNoticePageQuery(new PageQuery(), query.NoticeTitle,
            query.NoticeType, query.Status, query.CreateBy, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysNoticeExportVo
        {
            NoticeId = a.NoticeId,
            NoticeTitle = a.NoticeTitle,
            NoticeType = a.NoticeType,
            Status = a.Status,
            CreateByName = a.CreateByName,
            CreateTime = a.CreateTime
        }).ToList();
    }
}
