using RuoYi.Api.Contracts.Events;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Integration.IpLocation;
using RuoYi.Infrastructure.Persistence.Inbox;
using RuoYi.SharedKernel.Log;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 操作日志事件消费者（对应源 @Log → LogAspect 异步落库 sys_oper_log）。
/// 由表示层操作日志中间件在响应完成后发布；本 Handler 只负责持久化，不参与请求结果。
/// 全字段按 sys_oper_log 列宽截断（覆盖非中间件来源），超长不丢整行。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递仅多一行日志、无业务副作用，无需收件箱事务
public sealed class OperLogNotificationHandler(IFreeSql fsql, IIpLocationService ipLocation)
    : INotificationHandler<OperLogEvent>
{
    public async ValueTask Handle(OperLogEvent notification, CancellationToken cancellationToken)
    {
        // 源 SysOperLogServiceImpl：落库前按操作 IP 补全归属地
        var operLocation = notification.OperLocation;
        if (string.IsNullOrEmpty(operLocation) && !string.IsNullOrEmpty(notification.OperIp))
        {
            operLocation = ipLocation.Resolve(notification.OperIp);
        }

        await fsql.Insert(new SysOperLog
        {
            Title = LogFieldTruncator.Truncate(notification.Title, 50),
            BusinessType = notification.BusinessType,
            Method = LogFieldTruncator.Truncate(notification.Method, 200),
            RequestMethod = LogFieldTruncator.Truncate(notification.RequestMethod, 10),
            OperatorType = notification.OperatorType,
            OperName = LogFieldTruncator.Truncate(notification.OperName, 50),
            UserId = notification.UserId,
            DeptId = notification.DeptId,
            DeptName = LogFieldTruncator.Truncate(notification.DeptName, 50),
            ClientKey = LogFieldTruncator.Truncate(notification.ClientKey, 64),
            DeviceType = LogFieldTruncator.Truncate(notification.DeviceType, 32),
            Browser = LogFieldTruncator.Truncate(notification.Browser, 50),
            Os = LogFieldTruncator.Truncate(notification.Os, 50),
            OperUrl = LogFieldTruncator.Truncate(notification.OperUrl, 255),
            OperIp = LogFieldTruncator.Truncate(notification.OperIp, 128),
            OperLocation = LogFieldTruncator.Truncate(operLocation, 255),
            OperParam = LogFieldTruncator.Truncate(notification.OperParam, 2000),
            JsonResult = LogFieldTruncator.Truncate(notification.JsonResult, 2000),
            Status = notification.Status,
            ErrorMsg = LogFieldTruncator.Truncate(notification.ErrorMsg, 2000),
            OperTime = notification.OperTime,
            CostTime = notification.CostTime
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}