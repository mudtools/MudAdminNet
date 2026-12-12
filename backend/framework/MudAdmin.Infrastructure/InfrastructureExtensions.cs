using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Application.System;
using MudAdmin.Caching.Redis;
using MudAdmin.Identity;
using MudAdmin.Infrastructure.Hosting;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform;
using MudAdmin.SharedKernel.Options;

using System.Reflection;

namespace MudAdmin.Infrastructure;

/// <summary>
/// Web 宿主的基础设施装配入口（宿主 Program.cs 调用）：
/// 在执行端共用装配（持久化 / 缓存 / 权限 / 加密 / 端口兜底）之上，额外装载
/// Identity、Platform 其余能力与安装种子；Documents/Ai 仍由 Web 宿主显式装配。
/// 注意：认证管道（JwtBearer 事件）、MVC 过滤器、中间件与 JSON 管线属于表示层，由 Api 装配。
/// </summary>
public static partial class InfrastructureExtensions
{
    public static IServiceCollection AddMudAdminInfrastructure(this IServiceCollection services,
        IConfiguration configuration, Assembly[]? moduleAssemblies = null,
        bool registerOutboxRelay = true)
    {
        // 执行端共用的基础装配（含 Outbox 中继开关语义）：Web 侧开启中继
        services.AddMudAdminWorkerInfrastructure(configuration, moduleAssemblies,
            registerOutboxRelay: registerOutboxRelay);

        // Web 宿主行为开关（HTTPS 跳转 / 可信代理链）与种子补种开关：统一经 IOptions 读取
        services.Configure<WebOptions>(configuration.GetSection(WebOptions.SectionName));
        services.Configure<SeedsOptions>(configuration.GetSection(SeedsOptions.SectionName));

        services.AddMudAdminAiAssets(AiAssetInstallSeeds.Assets);
        services.AddMudAdminIdentity(configuration);
        services.AddMudAdminPlatform(configuration);

        return services;
    }

}
