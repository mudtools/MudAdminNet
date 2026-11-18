using FreeSql;

using Mediator;

using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence.Inbox;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 登录日志事件消费者（对应源登录成功/失败写入 sys_login_info）。
/// 由登录策略发布；发布方负责吞掉本 Handler 的异常，保证日志失败不影响登录结果。
/// 继承幂等基类：经 Outbox 重放时按 (message_id, handler) 去重，避免重复日志。
/// </summary>
public sealed class LoginInfoNotificationHandler(
    EventInbox inbox,
    IUnitOfWork unitOfWork,
    IFreeSql fsql) : IdempotentNotificationHandler<LoginInfoEvent>(inbox, unitOfWork)
{
    protected override async ValueTask HandleCore(LoginInfoEvent notification, CancellationToken cancellationToken)
    {
        await fsql.Insert(new SysLoginInfo
        {
            UserName = notification.UserName,
            ClientKey = notification.ClientKey,
            DeviceType = notification.DeviceType,
            Ipaddr = notification.Ipaddr,
            LoginLocation = notification.LoginLocation,
            Browser = notification.Browser,
            Os = notification.Os,
            Status = notification.Status,
            Msg = notification.Msg,
            LoginTime = notification.LoginTime
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}
