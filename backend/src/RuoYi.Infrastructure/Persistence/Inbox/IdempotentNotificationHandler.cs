using Mediator;

using RuoYi.Api.Contracts.Persistence;
using RuoYi.Infrastructure.Persistence.Outbox;

namespace RuoYi.Infrastructure.Persistence.Inbox;

/// <summary>
/// 幂等通知处理器基类（Inbox 模式，阶段 1）：
/// 由 Outbox 派发（存在 <see cref="OutboxMessageContext.CurrentMessageId"/>）时，
/// 在独立事务中先登记收件箱再执行副作用，二者同事务提交；
/// 重复投递命中唯一键直接跳过；处理器异常回滚收件箱记录，交由 Outbox 重试。
/// 普通进程内发布（无消息环境值）免除事务/去重开销，直接执行。
/// </summary>
public abstract class IdempotentNotificationHandler<TNotification>(
    EventInbox inbox,
    IUnitOfWork unitOfWork) : INotificationHandler<TNotification>
    where TNotification : INotification
{
    public async ValueTask Handle(TNotification notification, CancellationToken cancellationToken)
    {
        if (OutboxMessageContext.CurrentMessageId is null)
        {
            await HandleCore(notification, cancellationToken);
            return;
        }

        var handlerName = GetType().FullName ?? GetType().Name;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            if (!await inbox.TryBeginAsync(handlerName, cancellationToken))
            {
                // 已处理过：结束空事务，副作用不重复执行
                await unitOfWork.RollbackAsync(cancellationToken);
                return;
            }

            await HandleCore(notification, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>实际消费逻辑（数据库写入自动加入当前事务）</summary>
    protected abstract ValueTask HandleCore(TNotification notification, CancellationToken cancellationToken);
}
