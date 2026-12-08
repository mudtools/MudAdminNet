using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Persistence;

namespace MudAdmin.Application.Behaviors;

/// <summary>
/// 事务管道，仅对实现了 <see cref="ITransactionalCommand"/> 的 Command 生效；事务边界由 IUnitOfWork 端口表达，
/// Handler 不感知事务。提交成功后由工作单元派发聚合领域事件。
/// 顺序（用例级）：Validation → Transaction → Handler；请求级限流/鉴权/操作日志在中间件管道。
/// </summary>
public sealed partial class TransactionPipelineBehavior<TRequest, TResponse>(
    IUnitOfWork unitOfWork,
    ILogger<TransactionPipelineBehavior<TRequest, TResponse>>? logger = null)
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
            try
            {
                await unitOfWork.RollbackAsync(cancellationToken);
            }
            catch (Exception rollbackException)
            {
                // 回滚失败（典型场景：连接已 Broken）不得覆盖触发回滚的原始业务异常。
                if (logger is not null)
                {
                    Log.RollbackFailed(logger, rollbackException, typeof(TRequest).FullName ?? "未知命令");
                }
            }
            if (message is ICompensatingCommand compensatingCommand)
            {
                try
                {
                    await compensatingCommand.CompensateAsync(CancellationToken.None);
                }
                catch (Exception compensationException)
                {
                    if (logger is not null)
                    {
                        Log.CompensationFailed(logger, compensationException, typeof(TRequest).FullName ?? "未知命令");
                    }
                }
            }
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "事务命令 {CommandType} 回滚失败（已忽略，保留原始异常）")]
        public static partial void RollbackFailed(ILogger logger, Exception exception, string commandType);

        [LoggerMessage(Level = LogLevel.Error, Message = "事务命令 {CommandType} 失败后的副作用补偿也失败")]
        public static partial void CompensationFailed(ILogger logger, Exception exception, string commandType);
    }
}
