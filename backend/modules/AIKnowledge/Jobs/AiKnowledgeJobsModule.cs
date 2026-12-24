using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>Jobs 程序集入口：仅用于向调度端声明本模块执行器所在程序集，并装配索引请求派发服务。</summary>
public static class AiKnowledgeJobsModule
{
    public static Assembly Assembly => typeof(AiKnowledgeJobsModule).Assembly;

    /// <summary>
    /// 注册单篇索引执行入口。Job 类型已随调度语义注册为 Transient，执行入口需无条件可解析；
    /// 事件驱动派发服务再额外注册托管服务本身。
    /// </summary>
    public static IServiceCollection AddMudAdminAiKnowledgeIndexRunner(this IServiceCollection services)
    {
        services.TryAddTransient<AiKnowledgeIndexRunner>();
        return services;
    }

    /// <summary>
    /// 注册事件驱动的索引请求派发服务与单篇执行入口。只在会执行调度的宿主调用：
    /// 执行端恒调用，Api 仅在其自行执行任务的形态（管理端模式关闭）调用。
    /// 编译请求与索引请求同构消费：同一宿主内一并装配编译派发服务。
    /// </summary>
    public static IServiceCollection AddMudAdminAiKnowledgeIndexDispatcher(this IServiceCollection services)
    {
        services.AddMudAdminAiKnowledgeIndexRunner();
        services.AddHostedService<AiKnowledgeIndexDispatcher>();
        services.AddHostedService<AiKnowledgeCompileDispatcher>();
        return services;
    }

    /// <summary>
    /// 注册单个校对发布任务执行入口。与索引入口一致无条件可解析，
    /// 事件驱动派发服务再额外注册托管服务本身。
    /// </summary>
    public static IServiceCollection AddMudAdminAiKnowledgeOcrProofreadRunner(this IServiceCollection services)
    {
        services.TryAddTransient<AiKnowledgeOcrProofreadRunner>();
        return services;
    }

    /// <summary>
    /// 注册事件驱动的校对发布请求派发服务与单任务执行入口。只在会执行调度的宿主调用：
    /// 执行端恒调用，Api 仅在其自行执行任务的形态（管理端模式关闭）调用。
    /// </summary>
    public static IServiceCollection AddMudAdminAiKnowledgeOcrProofreadDispatcher(this IServiceCollection services)
    {
        services.AddMudAdminAiKnowledgeOcrProofreadRunner();
        services.AddHostedService<AiKnowledgeOcrProofreadDispatcher>();
        return services;
    }
}
