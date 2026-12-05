using FluentValidation;

using Mediator;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Behaviors;

/// <summary>
/// 用例级校验管道（对应源 jakarta.validation + GlobalExceptionHandler 的
/// "参数校验失败 → 第一条错误消息 → R 错误体"语义，docs/需求说明-01-系统基础设施.md 三级拦截"用例"层级）：
/// 在事务管道之前执行；任何一条校验失败即抛出 <see cref="ServiceException"/>（错误码 500，与源端
/// MethodArgumentNotValidException → R.fail(第一条 defaultMessage) 对齐），不进入 Handler。
/// 无匹配校验器时直通（Query/未加 Validator 的 Command 不受影响）。
/// 管道顺序（注册顺序即执行顺序）：Validation → Transaction → Handler。
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMessage
{
    public async ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next,
        CancellationToken cancellationToken)
    {
        if (validators.Any())
        {
            var context = new ValidationContext<TRequest>(message);
            var results = await Task.WhenAll(validators.Select(v => v.ValidateAsync(context, cancellationToken)));
            var failure = results.SelectMany(r => r.Errors).FirstOrDefault(f => f is not null);
            if (failure is not null)
            {
                // 与源端一致：R.fail(首条错误消息) → code 500；不做字段级结构化错误体
                throw new ServiceException(failure.ErrorMessage);
            }
        }

        return await next(message, cancellationToken);
    }
}