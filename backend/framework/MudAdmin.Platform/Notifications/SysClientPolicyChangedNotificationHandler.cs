using Mediator;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Platform.Notifications;

/// <summary>客户端策略提交后失效；重复投递幂等，失败由发件箱重试。</summary>
[SkipInbox]
public sealed class SysClientPolicyChangedNotificationHandler(
    IClientPolicyCacheInvalidator cacheInvalidator)
    : INotificationHandler<SysClientPolicyChangedEvent>
{
    public async ValueTask Handle(SysClientPolicyChangedEvent notification, CancellationToken cancellationToken)
    {
        foreach (var clientId in notification.ClientIds.Distinct(StringComparer.Ordinal))
        {
            await cacheInvalidator.InvalidateAsync(clientId, cancellationToken);
        }
    }
}