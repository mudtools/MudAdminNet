using FreeSql;

using Mediator;

using RuoYi.Api.Contracts.Events;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 操作日志事件消费者（对应源 @Log → LogAspect 异步落库 sys_oper_log）。
/// 由表示层操作日志中间件在响应完成后发布；本 Handler 只负责持久化，不参与请求结果。
/// 幂等由 <c>IdempotentNotificationPublisher</c> 统一处理（按 message_id + handler 去重）。
/// </summary>
public sealed class OperLogNotificationHandler(IFreeSql fsql) : INotificationHandler<OperLogEvent>
{
    public async ValueTask Handle(OperLogEvent notification, CancellationToken cancellationToken)
    {
        await fsql.Insert(new SysOperLog
        {
            Title = notification.Title,
            BusinessType = notification.BusinessType,
            Method = notification.Method,
            RequestMethod = notification.RequestMethod,
            OperatorType = notification.OperatorType,
            OperName = notification.OperName,
            UserId = notification.UserId,
            DeptId = notification.DeptId,
            DeptName = notification.DeptName,
            ClientKey = notification.ClientKey,
            DeviceType = notification.DeviceType,
            Browser = notification.Browser,
            Os = notification.Os,
            OperUrl = notification.OperUrl,
            OperIp = notification.OperIp,
            OperLocation = notification.OperLocation,
            OperParam = notification.OperParam,
            JsonResult = notification.JsonResult,
            Status = notification.Status,
            ErrorMsg = notification.ErrorMsg,
            OperTime = notification.OperTime,
            CostTime = notification.CostTime
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}
