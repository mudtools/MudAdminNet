using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Domain.System;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// 操作日志事件消费者（对应源 @Log → LogAspect 异步落库 sys_oper_log）。
/// 由表示层操作日志中间件在响应完成后发布；本 Handler 只负责持久化，不参与请求结果。
/// 全字段按 sys_oper_log 列宽截断（覆盖非中间件来源），超长不丢整行。
/// 落库失败记 Error + 计数，不向上抛：日志是旁路能力，反抛只会多一条失败日志。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递仅多一行日志、无业务副作用，无需收件箱事务
public sealed partial class OperLogNotificationHandler(
    IFreeSql fsql,
    IIpLocationService ipLocation,
    ILogger<OperLogNotificationHandler> logger)
    : INotificationHandler<OperLogEvent>
{
    public async ValueTask Handle(OperLogEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            // 源 SysOperLogServiceImpl：落库前按操作 IP 补全归属地。
            // 归属地只是旁路增强：解析失败（xdb 损坏/实现违约抛异常）降级为空值，日志本身必须照常落库。
            var operLocation = notification.OperLocation;
            if (string.IsNullOrEmpty(operLocation) && !string.IsNullOrEmpty(notification.OperIp))
            {
                try
                {
                    operLocation = ipLocation.Resolve(notification.OperIp);
                }
                catch (Exception ex)
                {
                    operLocation = null;
                    Log.LogWarning1(logger, ex, notification.OperIp);
                }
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
                CostTime = notification.CostTime,
                Action = LogFieldTruncator.Truncate(notification.Action, 50),
                TargetType = LogFieldTruncator.Truncate(notification.TargetType, 50),
                TargetId = LogFieldTruncator.Truncate(notification.TargetId, 128),
                TraceId = LogFieldTruncator.Truncate(notification.TraceId, 32)
            }).ExecuteAffrowsAsync(cancellationToken);

            OperLogMetrics.OnWritten();
        }
        catch (Exception ex)
        {
            OperLogMetrics.OnWriteFailed(ex.GetType().Name);
            Log.LogError1(logger, ex, notification.Title);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "操作日志归属地解析失败（IP {Ip}），已按空值落库")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string? ip);

        [LoggerMessage(Level = LogLevel.Error, Message = "操作日志落库失败（模块 {Title}），该条记录已丢失")]
        public static partial void LogError1(ILogger logger, Exception exception, string? title);
    }
}
