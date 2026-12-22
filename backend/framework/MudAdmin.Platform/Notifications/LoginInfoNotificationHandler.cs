using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// 登录日志事件消费者。
/// 由登录策略发布；本 Handler 只负责持久化，不参与登录结果。
/// 全字段按 sys_login_info 列宽截断（异常消息等超长不丢整行）。
/// 落库/归属地异常只记日志不向上抛：日志是旁路能力，反抛会污染登录结果。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递仅多一行日志、无业务副作用，无需收件箱事务
public sealed partial class LoginInfoNotificationHandler(
    IMonitorLogStore store,
    IIpLocationService ipLocation,
    ILogger<LoginInfoNotificationHandler> logger)
    : INotificationHandler<LoginInfoEvent>
{
    public async ValueTask Handle(LoginInfoEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            // 归属地只是旁路增强：解析失败（xdb 损坏/实现违约抛异常）降级为空值，日志本身必须照常落库。
            var loginLocation = notification.LoginLocation;
            if (string.IsNullOrEmpty(loginLocation) && !string.IsNullOrEmpty(notification.Ipaddr))
            {
                try
                {
                    loginLocation = ipLocation.Resolve(notification.Ipaddr);
                }
                catch (Exception ex)
                {
                    loginLocation = null;
                    Log.LogWarning1(logger, ex, notification.Ipaddr);
                }
            }

            await store.WriteLoginInfoAsync(notification, loginLocation, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogError1(logger, ex, notification.UserName);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志归属地解析失败（IP {Ip}），已按空值落库")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string? ip);

        [LoggerMessage(Level = LogLevel.Error, Message = "登录日志落库失败（用户 {UserName}），该条记录已丢失")]
        public static partial void LogError1(ILogger logger, Exception exception, string? userName);
    }
}