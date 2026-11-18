using FreeSql;

using Mediator;

using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence.Inbox;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 操作日志事件消费者（对应源 @Log → LogAspect 异步落库 sys_oper_log）。
/// 由表示层操作日志中间件在响应完成后发布；本 Handler 只负责持久化，不参与请求结果。
/// 继承幂等基类：经 Outbox 重放时按 (message_id, handler) 去重，避免重复日志。
/// </summary>
public sealed class OperLogNotificationHandler(
    EventInbox inbox,
    IUnitOfWork unitOfWork,
    IFreeSql fsql) : IdempotentNotificationHandler<OperLogEvent>(inbox, unitOfWork)
{
    protected override async ValueTask HandleCore(OperLogEvent notification, CancellationToken cancellationToken)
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
