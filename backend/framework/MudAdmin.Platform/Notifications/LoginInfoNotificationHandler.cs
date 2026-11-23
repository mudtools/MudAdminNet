using MudAdmin.Api.Contracts.Events;
using MudAdmin.Domain.System;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// 登录日志事件消费者（对应源登录成功/失败写入 sys_login_info）。
/// 由登录策略发布；发布方负责吞掉本 Handler 的异常，保证日志失败不影响登录结果。
/// 全字段按 sys_login_info 列宽截断（异常消息等超长不丢整行）。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递仅多一行日志、无业务副作用，无需收件箱事务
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
            UserName = LogFieldTruncator.Truncate(notification.UserName, 50),
            ClientKey = LogFieldTruncator.Truncate(notification.ClientKey, 64),
            DeviceType = LogFieldTruncator.Truncate(notification.DeviceType, 32),
            Ipaddr = LogFieldTruncator.Truncate(notification.Ipaddr, 128),
            LoginLocation = LogFieldTruncator.Truncate(loginLocation, 255),
            Browser = LogFieldTruncator.Truncate(notification.Browser, 50),
            Os = LogFieldTruncator.Truncate(notification.Os, 50),
            Status = LogFieldTruncator.Truncate(notification.Status, 1),
            Msg = LogFieldTruncator.Truncate(notification.Msg, 255),
            LoginTime = notification.LoginTime
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}