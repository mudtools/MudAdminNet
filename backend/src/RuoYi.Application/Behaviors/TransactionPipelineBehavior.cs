using RuoYi.Api.Contracts.Commands;
using Mediator;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;

namespace RuoYi.Application.Behaviors;

/// <summary>
/// 事务管道（对应源 @Transactional 语义）：
/// 仅对实现了 <see cref="ITransactionalCommand"/> 的 Command 生效；事务边界由 IUnitOfWork 端口表达，
/// Handler 不感知事务。提交成功后由工作单元派发聚合领域事件。
/// 顺序（用例级）：Validation → Transaction → Handler；请求级限流/鉴权/操作日志在中间件管道。
/// </summary>
public sealed class TransactionPipelineBehavior<TRequest, TResponse>(IUnitOfWork unitOfWork)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    private static readonly bool IsTransactional =
        typeof(ITransactionalCommand).IsAssignableFrom(typeof(TRequest));

    public async ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next,
        CancellationToken cancellationToken)
    {
        if (!IsTransactional)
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
