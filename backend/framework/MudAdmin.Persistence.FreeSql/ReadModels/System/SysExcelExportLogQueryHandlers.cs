using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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
