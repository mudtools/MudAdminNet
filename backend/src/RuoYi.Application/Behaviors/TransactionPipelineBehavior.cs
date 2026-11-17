using Mediator;

namespace RuoYi.Application.Behaviors;

/// <summary>
/// 事务管道（对应源 @Transactional 语义；docs §3.2“写侧 Command Handler 内 FreeSql UnitOfWork”）。
/// PoC 阶段：Demo 写命令均为单语句（数据库自带原子性），此处直通占位；
/// M1 起接入 CAP 事务 Outbox（业务写入与 cap.published 同库同事务）与 FreeSql MasterPool DbTransaction 绑定。
/// 管道顺序（用例级）：Validation → Transaction → Handler（请求级限流/鉴权/操作日志走中间件管道，不入 Behavior）。
/// </summary>
public sealed class TransactionPipelineBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    public ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next, CancellationToken cancellationToken)
    {
        // TODO(M1.8): 若 message is ICommand / ICommand<TResponse> → 开启 UoW（MasterPool+DbTransaction + CAP Outbox）
        return next(message, cancellationToken);
    }
}