using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Application.Install.Ports;

namespace MudAdmin.Seeding;

/// <summary>种子引擎装配入口（Web 宿主经 <c>AddMudAdminInstall</c> 间接调用；工具/测试可直接调用）。</summary>
public static class SeedingServiceCollectionExtensions
{
    /// <summary>注册种子声明/校验/落库/启动补种与演示数据服务。</summary>
    public static IServiceCollection AddMudAdminSeeding(this IServiceCollection services,
        Assembly[]? moduleAssemblies = null)
    {
        services.Configure<SeedOptions>(options => options.ModuleAssemblies = moduleAssemblies ?? []);

        services.AddSingleton<ModuleSeedSynchronizer>();
        services.AddScoped<IModuleSeedService, ModuleSeedService>();
        services.AddSingleton<DemoDataSeeder>();
        services.AddScoped<IDemoDataService, DemoDataService>();
        services.AddSingleton<StartupDataSynchronizer>();
        services.AddHostedService<ModuleSeedSyncHostedService>();
        services.AddHostedService<DemoSiteGuardHostedService>();

        return services;
    }
}