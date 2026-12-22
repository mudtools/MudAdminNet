using Mediator;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Caching;

namespace MudAdmin.Hosting.Composition;

/// <summary>
/// 组合根不变量启动自检：把隐式生命周期约束提前到部署期，避免运行期才暴露。
/// </summary>
public static class HostCompositionGuard
{
    public static void ValidateDiInvariants(this IServiceCollection services)
    {
        var publishers = services.Where(static d => d.ServiceType == typeof(INotificationPublisher)).ToList();
        if (publishers.Count > 0 && publishers.Any(static d => d.Lifetime != ServiceLifetime.Scoped))
        {
            throw new InvalidOperationException(
                "INotificationPublisher 必须为 Scoped：幂等发布器会延迟解析作用域服务，改为 Singleton 会导致根解析失败。");
        }

        var handlers = services.Where(static d => d.ServiceType == typeof(IConnectionSwappedHandler)).ToList();
        if (handlers.Count > 0 && handlers.Any(static d => d.Lifetime != ServiceLifetime.Singleton))
        {
            throw new InvalidOperationException(
                "IConnectionSwappedHandler 必须为 Singleton：RedisConnectionReloader 从根容器解析全部重连处理器。");
        }
    }
}
