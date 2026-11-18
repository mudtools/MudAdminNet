using Mediator;

using RuoYi.Api.Contracts.Persistence;
using RuoYi.Infrastructure.Persistence.Outbox;

namespace RuoYi.Infrastructure.Persistence.Inbox;

/// <summary>
/// 幂等通知发布器（Inbox 阶段 2，Mediator <see cref="INotificationPublisher"/> 扩展点）：
/// 在宿主 AddMediator 中通过 <c>NotificationPublisherType</c> 启用后，所有通知 Handler 自动获得幂等，
/// 无需继承基类或改造 Handler。
/// 有 Outbox 消息环境值时，逐个 Handler 开启事务：登记收件箱 → 执行 → 提交；
/// 已处理过的 Handler 直接跳过，异常回滚收件箱记录并向上抛出，由 Outbox 重试。
/// 无消息环境值（普通进程内发布）时退化为顺序调用，行为与原 ForeachAwaitPublisher 一致。
/// </summary>
public sealed class IdempotentNotificationPublisher(
    EventInbox inbox,
    IUnitOfWork unitOfWork) : INotificationPublisher
{
    public async ValueTask Publish<TNotification>(
        NotificationHandlers<TNotification> handlers,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        foreach (var handler in handlers)
        {
            await InvokeAsync(handler, notification, cancellationToken);
        }
    }

    private async ValueTask InvokeAsync<TNotification>(
        INotificationHandler<TNotification> handler,
        TNotification notification,
        CancellationToken cancellationToken)
        where TNotification : INotification
    {
        if (OutboxMessageContext.CurrentMessageId is null)
        {
            await handler.Handle(notification, cancellationToken);
            return;
        }

        var handlerName = handler.GetType().FullName ?? handler.GetType().Name;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            if (!await inbox.TryBeginAsync(handlerName, cancellationToken))
            {
                // 已处理过：结束空事务，副作用不重复执行
                await unitOfWork.RollbackAsync(cancellationToken);
                return;
            }

            await handler.Handle(notification, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
