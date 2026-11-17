using FluentValidation;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Application.Behaviors;

namespace RuoYi.Application;

/// <summary>
/// 应用层装配（宿主在 AddMediator(Scoped) 前调用）：
/// FluentValidation（用例级校验）+ 管道 Behaviors（Transaction 等）。
/// 注意：Mediator 容器注册由宿主调用（SourceGenerator 只装在 Api/Worker，docs §3.2）。
/// </summary>
public static class ApplicationExtensions
{
    public static IServiceCollection AddRuoYiApplication(this IServiceCollection services)
    {
        // 用例级校验：Handler 前执行（管道顺序 Validation(中间件/Validator) → Transaction → Handler）
        services.AddValidatorsFromAssembly(typeof(ApplicationExtensions).Assembly);

        // 事务管道
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(TransactionPipelineBehavior<,>));

        return services;
    }
}