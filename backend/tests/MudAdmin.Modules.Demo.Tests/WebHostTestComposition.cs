using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Identity;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Testing;

/// <summary>
/// 测试内手工拼装的 Web 宿主装配，等价于 Api 的 <c>WebInfrastructureExtensions.AddMudAdminInfrastructure</c>。
/// 刻意不引用 Api 宿主：本工程自装 Mediator 源生成器，引用 Api 会使 <c>AddMediator</c> 出现二义性。
/// </summary>
public static class WebHostTestComposition
{
    public static IServiceCollection AddMudAdminTestWeb(this IServiceCollection services,
        IConfiguration configuration, Assembly[]? moduleAssemblies = null)
    {
        services.AddMudAdminWorkerInfrastructure(configuration, moduleAssemblies, registerOutboxRelay: true);
        services.Configure<WebOptions>(configuration.GetSection(WebOptions.SectionName));
        services.Configure<SeedsOptions>(configuration.GetSection(SeedsOptions.SectionName));
        services.AddMudAdminAiAssets(AiAssetInstallSeeds.Assets);
        services.AddMudAdminIdentity(configuration);
        services.AddMudAdminPlatform(configuration);
        return services;
    }
}