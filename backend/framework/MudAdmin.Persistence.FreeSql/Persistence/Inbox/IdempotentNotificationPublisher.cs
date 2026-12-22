using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Persistence.FreeSql.Persistence.Inbox;

/// <summary>
/// 幂等通知发布器（Inbox 阶段 2，Mediator <see cref="INotificationPublisher"/> 扩展点）：
/// 在宿主 AddMediator 中通过 <c>NotificationPublisherType</c> 启用后，所有通知 Handler 自动获得幂等，
/// 无需继承基类或改造 Handler。
/// 仅对"顶层 Outbox 派发"包装 Inbox；消费者内部的直接发布复用外层事务与外层去重，不再重复包装。
/// 有消息环境值时，逐个 Handler 开启事务：登记收件箱 → 执行 → 提交；
/// 已处理过的 Handler 直接跳过，异常回滚收件箱记录并向上抛出，由 Outbox 重试。
/// 无消息环境值（普通进程内发布）时退化为顺序调用，行为与原 ForeachAwaitPublisher 一致。
/// </summary>
public sealed partial class IdempotentNotificationPublisher(
    IServiceProvider services,
    ILogger<IdempotentNotificationPublisher> logger) : INotificationPublisher
{
    // 延迟解析数据库相关依赖：Mediator 构造时会立即解析发布器，
    // 不能让无数据库配置的宿主（如构建期容器校验）在启动阶段触发 FreeSql 连接构建。
    private EventInbox? _inbox;
    private MudAdmin.Api.Contracts.Persistence.IUnitOfWork? _unitOfWork;

    private EventInbox Inbox => _inbox ??= services.GetRequiredService<EventInbox>();

    private MudAdmin.Api.Contracts.Persistence.IUnitOfWork UnitOfWork => _unitOfWork ??= services.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();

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
        // 普通进程内发布，或消费者内部的直接发布：不单独去重（外层事务/外层 Inbox 已覆盖）
        if (OutboxMessageContext.CurrentMessageId is null || OutboxMessageContext.IsInsideConsumer)
        {
            await handler.Handle(notification, cancellationToken);
            return;
        }

        // 显式豁免：纯日志/只读/自带幂等键的外部 I/O Handler
        if (Attribute.IsDefined(handler.GetType(), typeof(SkipInboxAttribute)))
        {
            using (OutboxMessageContext.EnterConsumer())
            {
                await handler.Handle(notification, cancellationToken);
            }
            return;
        }

        var handlerName = handler.GetType().FullName ?? handler.GetType().Name;

        // 事务外快速路径：崩溃重放/租约接管等重复投递直接跳过，避免无谓事务
        if (await Inbox.IsProcessedAsync(handlerName, cancellationToken))
        {
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxConsumerSkipped();
            Log.LogDebug1(logger, handlerName, OutboxMessageContext.CurrentMessageId);
            return;
        }

        var ownsRoot = UnitOfWork.Depth == 0;
        await UnitOfWork.BeginAsync(cancellationToken);
        try
        {
            if (!await Inbox.TryBeginAsync(handlerName, cancellationToken))
            {
                MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxConsumerSkipped();
                Log.LogDebug2(logger, handlerName, OutboxMessageContext.CurrentMessageId);

                // 只关闭本层作用域，不得回滚外层事务；根作用域下回滚空事务
                if (ownsRoot)
                {
                    await UnitOfWork.RollbackAsync(cancellationToken);
                }
                else
                {
                    await UnitOfWork.CommitAsync(cancellationToken);
                }
                return;
            }

            using (OutboxMessageContext.EnterConsumer())
            {
                await handler.Handle(notification, cancellationToken);
            }
            await UnitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            // 失败采用全有或全无语义；嵌套场景由外层统一回滚
            await UnitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "发件箱消息已由该处理器处理，跳过：{Handler} #{MessageId}")]
        public static partial void LogDebug1(ILogger logger, string handler, long? messageId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "发件箱消息已被并发/其他实例处理，跳过：{Handler} #{MessageId}")]
        public static partial void LogDebug2(ILogger logger, string handler, long? messageId);

    }
}
