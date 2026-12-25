using Microsoft.Extensions.Logging;

using Mediator;

using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Behaviors;

/// <summary>
/// 补偿管道（事务行为外层）：命令失败并完成回滚后执行 <see cref="ICompensatingCommand"/> 的副作用清理。
/// 补偿使用 CancellationToken.None（原请求令牌可能已取消），补偿失败只记录、不替换原始异常；
/// 嵌套命令各自按标记补偿一次，重试路径重复补偿属既有语义（由命令自身保证幂等）。
/// </summary>
public sealed partial class CompensationBehavior<TRequest, TResponse>(
    ILogger<CompensationBehavior<TRequest, TResponse>>? logger = null)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    public async ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next(message, cancellationToken);
        }
        catch
        {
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

            // 原样抛出（含原始堆栈）：补偿不得改写触发回滚的业务异常。
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "事务命令 {CommandType} 失败后的副作用补偿也失败")]
        public static partial void CompensationFailed(ILogger logger, Exception exception, string commandType);
    }
}
