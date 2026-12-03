using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// 登录日志事件消费者（对应源登录成功/失败写入 sys_login_info）。
/// 由登录策略发布；发布方负责吞掉本 Handler 的异常，保证日志失败不影响登录结果。
/// 全字段按 sys_login_info 列宽截断（异常消息等超长不丢整行）。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递仅多一行日志、无业务副作用，无需收件箱事务
public sealed class LoginInfoNotificationHandler(IMonitorLogStore store, IIpLocationService ipLocation)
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

        await store.WriteLoginInfoAsync(notification, loginLocation, cancellationToken);
    }
}