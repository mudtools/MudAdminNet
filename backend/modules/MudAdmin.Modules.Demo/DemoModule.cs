using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Demo.Application.Ports;
using MudAdmin.Modules.Demo.Persistence;

namespace MudAdmin.Modules.Demo;

/// <summary>
/// 演示模块装配入口（模块范式样板，docs/module-refactor-plan.md §5）：
/// 宿主接线两步——ModuleAssemblies 清单加入 <see cref="Assembly"/>（映射/调度/ApplicationPart 共用），
/// 再调用 <see cref="AddMudAdminDemoModule"/> 注册模块私有服务。
/// 实体映射经 <see cref="DemoEntityMappings"/>（IEntityMappingContributor）由清单扫描自动生效；
/// Command/Query/Notification Handler 由宿主 Mediator 源生成器扫描本程序集注册。
/// </summary>
public static class DemoModule
{
    public static Assembly Assembly => typeof(DemoModule).Assembly;

    public static IServiceCollection AddMudAdminDemoModule(this IServiceCollection services)
    {
        services.AddScoped<ITestDemoRepository, TestDemoRepository>();
        return services;
    }
}