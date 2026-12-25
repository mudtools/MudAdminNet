using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Infrastructure.Abstractions.Http;

namespace MudAdmin.Http.Outbound;

/// <summary>
/// 统一出站适配器的装配入口（组合根唯一调用点）：为全部登记出口注册命名客户端与统一护栏管道。
/// 全仓禁止在其它位置调用 <c>AddHttpClient</c> / 构造 <c>HttpClient</c>（终态门禁强制）。
/// </summary>
public static class OutboundServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminOutboundHttp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHttpClient();
        foreach (var registration in OutboundClientCatalog.Registrations)
        {
            var client = services.AddHttpClient(registration.Key, value =>
            {
                value.Timeout = registration.Timeout;
            });
            client.ConfigurePrimaryHttpMessageHandler(provider =>
                provider.GetRequiredService<OutboundHttpHandlerFactory>().CreateHandler(registration));

            if (registration.Retryable)
            {
                // 仅显式登记为可重试的出口挂弹性管道（社交 OAuth），其余出站保持"不自动重试"语义
                client.AddStandardResilienceHandler();
            }
        }

        services.TryAddSingleton<OutboundHttpHandlerFactory>();
        services.TryAddSingleton<IOutboundHttpClient, OutboundHttpClient>();
        return services;
    }
}
