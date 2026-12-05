using FluentValidation;

using MudAdmin.Application.Behaviors;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.System;

namespace MudAdmin.Application;

/// <summary>
/// 应用层装配（宿主在 AddMediator(Scoped) 前调用）：
/// FluentValidation（用例级校验）+ 管道 Behaviors（Transaction 等）。
/// 注意：Mediator 容器注册由宿主调用（SourceGenerator 只装在 Api/Worker，docs/需求说明-01-系统基础设施.md）。
/// </summary>
public static class ApplicationExtensions
{
    public static IServiceCollection AddMudAdminApplication(this IServiceCollection services)
    {
        // 用例级校验：Handler 前执行（管道顺序 Validation → Transaction → Handler；先注册者为外层）
        services.AddValidatorsFromAssembly(typeof(ApplicationExtensions).Assembly);
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<IKnowledgeFileWriter, KnowledgeFileWriter>();
        services.AddScoped<IDocumentFileStore, DocumentFileStore>();
        services.AddScoped<System.AiAgentPublishValidator>();

        // 事务管道
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(TransactionPipelineBehavior<,>));

        return services;
    }
}