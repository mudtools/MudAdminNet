using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Yarp.ReverseProxy.Configuration;

namespace RuoYi.Gateway;

/// <summary>网关装配扩展</summary>
public static class GatewayExtensions
{
    public static IServiceCollection AddRuoYiGateway(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<StranglerOptions>(configuration.GetSection("Strangler"));
        services.AddSingleton<IStranglerRouter, StranglerRouter>();
        services.AddSingleton<IProxyConfigProvider, StranglerProxyConfigProvider>();
        services.AddReverseProxy();
        return services;
    }

    public static WebApplication UseRuoYiGateway(this WebApplication app)
    {
        app.MapReverseProxy();
        return app;
    }
}
