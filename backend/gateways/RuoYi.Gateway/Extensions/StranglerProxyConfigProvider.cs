using Microsoft.Extensions.Primitives;

using Yarp.ReverseProxy.Configuration;

namespace RuoYi.Gateway;

/// <summary>YARP 配置提供者：依据切流快照动态生成路由与集群（支持热更新）</summary>
public sealed class StranglerProxyConfigProvider(IStranglerRouter router) : IProxyConfigProvider
{
    private sealed class Snapshot(
        IReadOnlyList<RouteConfig> routes,
        IReadOnlyList<ClusterConfig> clusters,
        IChangeToken changeToken) : IProxyConfig
    {
        public IReadOnlyList<RouteConfig> Routes { get; } = routes;
        public IReadOnlyList<ClusterConfig> Clusters { get; } = clusters;
        public IChangeToken ChangeToken { get; } = changeToken;
    }

    public IProxyConfig GetConfig() => Build(router.Current);

    private static Snapshot Build(StranglerSnapshot state)
    {
        var clusters = new List<ClusterConfig>
        {
            new()
            {
                ClusterId = "java",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["primary"] = new() { Address = state.JavaCluster }
                }
            },
            new()
            {
                ClusterId = "dotnet",
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    ["primary"] = new() { Address = state.DotNetCluster }
                }
            }
        };

        // 每个已配置模块生成一条前缀路由 → 对应集群；Resolve 决定目标（KillSwitch 优先回 Java）
        var routes = new List<RouteConfig>();
        var index = 0;
        foreach (var prefix in state.Modules.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var stack = state.Resolve(prefix);
            routes.Add(new RouteConfig
            {
                RouteId = $"strangler-{index++}",
                ClusterId = stack == TargetStack.DotNet ? "dotnet" : "java",
                Match = new RouteMatch { Path = prefix + "/{**catch-all}" },
                // 透传客户端真实 IP/协议，保持 Java 源端 getClientIP 语义
                Transforms =
                [
                    new Dictionary<string, string> { ["X-Forwarded"] = "Set" }
                ]
            });
        }

        return new Snapshot(routes, clusters, state.ChangeToken);
    }
}
