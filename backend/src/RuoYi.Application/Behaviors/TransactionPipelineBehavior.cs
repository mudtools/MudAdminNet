using Mediator;
using RuoYi.Domain.Common;

namespace RuoYi.Application.Behaviors;

/// <summary>
/// 事务管道（对应源 @Transactional 语义）：
/// 仅对 Command 生效，事务边界由 IUnitOfWork 端口表达（实现见 Infrastructure），Handler 不感知事务。
/// 顺序（用例级）：Validation → Transaction → Handler；请求级限流/鉴权/操作日志在中间件管道，不进 Behavior。
/// 后续接入 CAP Outbox 时，Outbox 写入复用同一事务作用域即可获得同库同事务语义。
/// </summary>
public sealed class TransactionPipelineBehavior<TRequest, TResponse>(IUnitOfWork unitOfWork)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    private static readonly bool IsCommand = typeof(IBaseCommand).IsAssignableFrom(typeof(TRequest));

    public async ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next,
        CancellationToken cancellationToken)
    {
        if (!IsCommand)
        {
            return await next(message, cancellationToken);
        }

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var response = await next(message, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return response;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
