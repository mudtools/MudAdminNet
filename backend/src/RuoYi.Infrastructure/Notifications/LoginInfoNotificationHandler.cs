using FreeSql;

using Mediator;

using RuoYi.Api.Contracts.Events;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Integration.IpLocation;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 登录日志事件消费者（对应源登录成功/失败写入 sys_login_info）。
/// 由登录策略发布；发布方负责吞掉本 Handler 的异常，保证日志失败不影响登录结果。
/// 幂等由 <c>IdempotentNotificationPublisher</c> 统一处理（按 message_id + handler 去重）。
/// </summary>
public sealed class LoginInfoNotificationHandler(IFreeSql fsql, IIpLocationService ipLocation)
    : INotificationHandler<LoginInfoEvent>
{
    public async ValueTask Handle(LoginInfoEvent notification, CancellationToken cancellationToken)
    {
        // 源 SysLoginInfoServiceImpl：落库前按 IP 补全归属地（登录用户上下文缺失时兜底）
        var loginLocation = notification.LoginLocation;
        if (string.IsNullOrEmpty(loginLocation) && !string.IsNullOrEmpty(notification.Ipaddr))
        {
            loginLocation = ipLocation.Resolve(notification.Ipaddr);
        }

        await fsql.Insert(new SysLoginInfo
        {
            UserName = notification.UserName,
            ClientKey = notification.ClientKey,
            DeviceType = notification.DeviceType,
            Ipaddr = notification.Ipaddr,
            LoginLocation = loginLocation,
            Browser = notification.Browser,
            Os = notification.Os,
            Status = notification.Status,
            Msg = notification.Msg,
            LoginTime = notification.LoginTime
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}
