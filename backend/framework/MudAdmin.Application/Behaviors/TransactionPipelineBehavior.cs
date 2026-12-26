using Microsoft.Extensions.Logging;

using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Transactions;

namespace MudAdmin.Application.Behaviors;

/// <summary>
/// 事务管道：所有 <c>ICommand</c> 默认开启数据库事务，仅显式实现 <see cref="INonTransactionalCommand"/>
/// 的命令跳过；事务边界由 IUnitOfWork 端口表达，Handler 不感知事务。提交成功后由工作单元派发聚合领域事件。
/// 顺序（用例级）：Validation → Compensation → Transaction → Handler；请求级限流/鉴权/操作日志在中间件管道。
/// </summary>
public sealed partial class TransactionPipelineBehavior<TRequest, TResponse>(
    IUnitOfWork unitOfWork,
    ILogger<TransactionPipelineBehavior<TRequest, TResponse>>? logger = null)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    private static readonly bool IsTransactional =
        IsCommand(typeof(TRequest)) && !typeof(INonTransactionalCommand).IsAssignableFrom(typeof(TRequest));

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
        catch (Exception exception)
        {
            // 登记首次业务根因：内层回滚据此标记 rollback-only，最终由 TransactionAbortedException 携带抛出
            TransactionFailureContext.Report(exception);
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

            throw;
        }
    }

    /// <summary>仅命令走默认事务；查询与其他请求直通（Mediated 3 中命令与查询同为 IRequest）</summary>
    private static bool IsCommand(Type requestType)
        => requestType.GetInterfaces().Any(interfaceType =>
            interfaceType.IsGenericType && interfaceType.GetGenericTypeDefinition() == typeof(ICommand<>));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "事务命令 {CommandType} 回滚失败（已忽略，保留原始异常）")]
        public static partial void RollbackFailed(ILogger logger, Exception exception, string commandType);
    }
}
