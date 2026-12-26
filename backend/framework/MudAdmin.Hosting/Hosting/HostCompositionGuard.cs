using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;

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

    /// <summary>
    /// Inbox 稳定键启动自检：本宿主注册的全部通知处理器必须标注 [InboxHandler]（或 [SkipInbox] 旁路），
    /// 未标注者在 AddMediator 之后立即失败，避免把去重键漂移推迟到首次投递或永远不暴露。
    /// 只读注册描述符，不实例化任何处理器与数据库依赖。
    /// </summary>
    public static void ValidateInboxHandlerKeys(this IServiceCollection services)
    {
        var factoryRegistrations = services
            .Where(static descriptor => descriptor.ServiceType.IsGenericType
                                        && descriptor.ServiceType.GetGenericTypeDefinition() == typeof(INotificationHandler<>))
            .ToList();
        if (factoryRegistrations.Count == 0)
        {
            return;
        }

        var handlerTypes = services
            .Select(static descriptor => descriptor.ImplementationType)
            .Where(static type => type is not null)
            .Select(static type => type!)
            .Distinct()
            .Where(IsNotificationHandler)
            .ToList();

        // Mediator 会把每个处理器自注册为具体类型；若只见包装注册、取不到具体实现，说明生成器形态已变，
        // 此时不能放行（否则门禁空转）。
        if (handlerTypes.Count == 0)
        {
            throw new InvalidOperationException(
                "已注册 INotificationHandler<> 包装却取不到处理器具体类型，无法执行 Inbox 稳定键自检（注册形态可能已变化）。");
        }

        foreach (var handlerType in handlerTypes)
        {
            if (InboxHandlerKeys.IsSkipped(handlerType))
            {
                continue;
            }

            InboxHandlerKeys.ResolveKey(handlerType);
        }
    }

    /// <summary>
    /// 中继角色启动自检：<c>Outbox:Relay:Mode</c> 若声明则必须可解析为三态枚举之一；
    /// 未声明时由持久化装配按 Primary 兜底。四宿主矩阵与消费者覆盖由架构门禁核对。
    /// </summary>
    public static void ValidateOutboxRelayMode(this IConfiguration configuration)
    {
        var raw = configuration.GetSection("Outbox:Relay:Mode").Get<string>();
        if (raw is null)
        {
            return;
        }

        if (!Enum.TryParse<OutboxRelayMode>(raw, ignoreCase: true, out _))
        {
            throw new InvalidOperationException(
                $"Outbox:Relay:Mode 取值非法：{raw}（允许 Primary/Failover/Disabled）。");
        }
    }

    private static bool IsNotificationHandler(Type type)
        => type.GetInterfaces().Any(static interfaceType => interfaceType.IsGenericType
                                                           && interfaceType.GetGenericTypeDefinition() == typeof(INotificationHandler<>));
}
