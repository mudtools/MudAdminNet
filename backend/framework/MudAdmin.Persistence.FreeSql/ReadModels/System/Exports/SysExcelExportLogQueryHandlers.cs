using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.Monitor;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 导出实现：复用各模块分页 Handler（PageQuery 默认 PageSize=int.MaxValue 即查全部），
// 因此数据权限、默认排序、筛选语义与列表完全一致；导出列由响应 Vo 上的 [ExcelColumn] 声明。

/// <summary>操作日志导出 Handler</summary>
public sealed class GetSysOperLogExportQueryHandler(GetSysOperLogPageQueryHandler inner)
    : IQueryHandler<GetSysOperLogExportQuery, IReadOnlyList<SysOperLogVo>>
{
    public async ValueTask<IReadOnlyList<SysOperLogVo>> Handle(GetSysOperLogExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysOperLogPageQuery(new PageQuery(), query.Title,
            query.BusinessType, query.BusinessTypes, query.OperName, query.OperIp, query.Status,
            query.BeginTime, query.EndTime, query.Keyword, query.Action, query.TraceId,
            query.ClientKey, query.DeviceType), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>登录日志导出 Handler</summary>
public sealed class GetSysLoginInfoExportQueryHandler(GetSysLoginInfoPageQueryHandler inner)
    : IQueryHandler<GetSysLoginInfoExportQuery, IReadOnlyList<SysLoginInfoVo>>
{
    public async ValueTask<IReadOnlyList<SysLoginInfoVo>> Handle(GetSysLoginInfoExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysLoginInfoPageQuery(new PageQuery(), query.UserName,
            query.ClientKey, query.DeviceType, query.Ipaddr, query.Status, query.BeginTime, query.EndTime,
            query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>公告导出 Handler</summary>
public sealed class GetSysNoticeExportQueryHandler(GetSysNoticePageQueryHandler inner)
    : IQueryHandler<GetSysNoticeExportQuery, IReadOnlyList<SysNoticeVo>>
{
    public async ValueTask<IReadOnlyList<SysNoticeVo>> Handle(GetSysNoticeExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysNoticePageQuery(new PageQuery(), query.NoticeTitle,
            query.NoticeType, query.Status, query.CreateBy, query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}
