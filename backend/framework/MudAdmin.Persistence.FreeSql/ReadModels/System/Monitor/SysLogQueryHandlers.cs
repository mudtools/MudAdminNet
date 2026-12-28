using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 操作日志分页 Handler（默认 oper_id 降序）。
/// 读侧走读写分离入口：无事务走从库，事务中回退主库（日志可接受复制延迟）。
/// </summary>
public sealed class GetSysOperLogPageQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetSysOperLogPageQuery, PageResult<SysOperLogVo>>
{
    public async ValueTask<PageResult<SysOperLogVo>> Handle(GetSysOperLogPageQuery query, CancellationToken cancellationToken)
    {
        // 关键词下限 2 字符：单字符 %x% 命中率极高，等于全表扫描（列表页误触会拖垮从库）
        var keyword = query.Keyword is { Length: >= 2 } value ? value : null;

        var select = db.Orm.Select<SysOperLog>()
            .WhereIf(!string.IsNullOrEmpty(query.Title), a => a.Title!.Contains(query.Title!))
            .WhereIf(query.BusinessType.HasValue, a => a.BusinessType == query.BusinessType)
            .WhereIf(query.BusinessTypes is { Length: > 0 }, a => query.BusinessTypes!.Contains(a.BusinessType))
            .WhereIf(!string.IsNullOrEmpty(query.OperName), a => a.OperName!.Contains(query.OperName!))
            .WhereIf(!string.IsNullOrEmpty(query.OperIp), a => a.OperIp!.Contains(query.OperIp!))
            .WhereIf(query.Status.HasValue, a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrEmpty(query.ClientKey), a => a.ClientKey == query.ClientKey)
            .WhereIf(!string.IsNullOrEmpty(query.DeviceType), a => a.DeviceType == query.DeviceType)
            .WhereIf(!string.IsNullOrEmpty(query.Action), a => a.Action!.Contains(query.Action!))
            .WhereIf(!string.IsNullOrEmpty(query.TraceId), a => a.TraceId == query.TraceId)
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a =>
                a.Title!.Contains(keyword!) ||
                a.OperName!.Contains(keyword!) ||
                a.OperIp!.Contains(keyword!) ||
                a.OperUrl!.Contains(keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.OperTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.OperTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 用户排序优先（FreeSql 首个 OrderBy 为主排序），默认 oper_id 降序仅作末位 tiebreaker
        foreach (var order in OrderByMapper.Map<SysOperLog>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        select = select.OrderByDescending(a => a.OperId);

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysOperLogVo
            {
                OperId = a.OperId,
                Title = a.Title,
                BusinessType = a.BusinessType,
                Method = a.Method,
                RequestMethod = a.RequestMethod,
                OperatorType = a.OperatorType,
                OperName = a.OperName,
                UserId = a.UserId,
                DeptId = a.DeptId,
                DeptName = a.DeptName,
                ClientKey = a.ClientKey,
                DeviceType = a.DeviceType,
                Browser = a.Browser,
                Os = a.Os,
                OperUrl = a.OperUrl,
                OperIp = a.OperIp,
                OperLocation = a.OperLocation,
                OperParam = a.OperParam,
                JsonResult = a.JsonResult,
                Status = a.Status,
                ErrorMsg = a.ErrorMsg,
                OperTime = a.OperTime,
                CostTime = a.CostTime,
                Action = a.Action,
                TargetType = a.TargetType,
                TargetId = a.TargetId,
                TraceId = a.TraceId
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>
/// 登录日志分页 Handler（默认 info_id 降序）。
/// 读侧走读写分离入口：无事务走从库，事务中回退主库。
/// </summary>
public sealed class GetSysLoginInfoPageQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetSysLoginInfoPageQuery, PageResult<SysLoginInfoVo>>
{
    public async ValueTask<PageResult<SysLoginInfoVo>> Handle(GetSysLoginInfoPageQuery query, CancellationToken cancellationToken)
    {
        var select = db.Orm.Select<SysLoginInfo>()
            .WhereIf(!string.IsNullOrEmpty(query.UserName), a => a.UserName!.Contains(query.UserName!))
            .WhereIf(!string.IsNullOrEmpty(query.ClientKey), a => a.ClientKey == query.ClientKey)
            .WhereIf(!string.IsNullOrEmpty(query.DeviceType), a => a.DeviceType == query.DeviceType)
            .WhereIf(!string.IsNullOrEmpty(query.Ipaddr), a => a.Ipaddr!.Contains(query.Ipaddr!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.UserName!.Contains(query.Keyword!) ||
                a.Ipaddr!.Contains(query.Keyword!) ||
                a.LoginLocation!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.LoginTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.LoginTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 用户排序优先，默认 info_id 降序仅作末位 tiebreaker（FreeSql 首个 OrderBy 为主排序）
        foreach (var order in OrderByMapper.Map<SysLoginInfo>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        select = select.OrderByDescending(a => a.InfoId);

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysLoginInfoVo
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
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}
