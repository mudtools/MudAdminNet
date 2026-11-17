using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Yarp.ReverseProxy.Configuration;

namespace RuoYi.Gateway;

/// <summary>目标栈（Java 源端 / .NET 新栈）</summary>
public enum TargetStack
{
    Java,
    DotNet
}

/// <summary>
/// 分流配置（对应 docs §3.1 绞杀者模式）：
/// <c>Strangler:Modules</c> 按模块前缀配置目标栈；<c>Strangler:KillSwitch</c> 为 true 时全部回切 Java。
/// </summary>
public sealed class StranglerOptions
{
    /// <summary>Java 源端集群地址（如 http://127.0.0.1:8080/）</summary>
    public string JavaCluster { get; set; } = "http://127.0.0.1:8080/";

    /// <summary>.NET 新栈集群地址（如 http://127.0.0.1:5082/）</summary>
    public string DotNetCluster { get; set; } = "http://127.0.0.1:5082/";

    /// <summary>是否启用 .NET 栈（false 表示完全未切换，全部流量走 Java）</summary>
    public bool DotNetEnabled { get; set; } = true;

    /// <summary>紧急回切开关：true 时忽略模块配置，全部流量回 Java（docs §7.2 回切演练）</summary>
    public bool KillSwitch { get; set; }

    /// <summary>模块 → 目标栈（key 为路由前缀，如 "/demo"、"/system/user"）</summary>
    public Dictionary<string, TargetStack> Modules { get; set; } = [];

    /// <summary>外部切流覆盖文件（可选；reloadOnChange 热更新，运维无需改主配置/重启）</summary>
    public string? OverrideFile { get; set; }
}

/// <summary>切流快照（不可变，供 YARP 构建路由与 /gateway/strangler 观测）</summary>
public sealed record StranglerSnapshot(
    bool KillSwitch,
    bool DotNetEnabled,
    string JavaCluster,
    string DotNetCluster,
    string? OverrideFile,
    IReadOnlyDictionary<string, TargetStack> Modules,
    IChangeToken ChangeToken)
{
    /// <summary>按路径解析目标栈（最长前缀匹配；未命中默认 Java）</summary>
    public TargetStack Resolve(string path)
    {
        if (KillSwitch || !DotNetEnabled)
        {
            return TargetStack.Java;
        }

        var normalized = Normalize(path);
        var best = Modules
            .Where(kv => normalized.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)
                         || normalized.StartsWith(kv.Key + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(kv => kv.Key.Length)
            .Select(kv => (TargetStack?)kv.Value)
            .FirstOrDefault();

        // 渐进切流：白名单式切量，未配置模块默认留在 Java
        return best ?? TargetStack.Java;
    }

    /// <summary>输出到 /gateway/strangler 的可读结构</summary>
    public object ToReport()
        => new
        {
            killSwitch = KillSwitch,
            dotNetEnabled = DotNetEnabled,
            java = JavaCluster,
            dotNet = DotNetCluster,
            overrideFile = OverrideFile,
            modules = Modules.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value.ToString())
        };

    internal static string Normalize(string path)
    {
        var value = path.Trim();
        if (!value.StartsWith('/'))
        {
            value = "/" + value;
        }
        return value.Length > 1 ? value.TrimEnd('/') : value;
    }
}

/// <summary>分流路由器：对外只暴露快照（线程安全，配置变更时原子替换）</summary>
public interface IStranglerRouter
{
    /// <summary>当前切流快照</summary>
    StranglerSnapshot Current { get; }

    /// <summary>配置变更信号（YARP IProxyConfigProvider 据此热更新路由）</summary>
    IChangeToken GetReloadToken();
}

/// <summary>
/// 配置驱动的分流路由实现：
/// 主配置 + 可选外部覆盖文件（reloadOnChange），文件变更时重建快照并触发 YARP 重载。
/// </summary>
public sealed class StranglerRouter : IStranglerRouter, IDisposable
{
    private readonly IConfigurationRoot _root;
    private readonly IDisposable _reloadRegistration;
    private StranglerSnapshot _current;

    public StranglerRouter(IConfiguration configuration)
        : this(configuration, AppContext.BaseDirectory)
    {
    }

    /// <summary>允许指定覆盖文件的基准目录（默认进程输出目录；测试可注入临时目录）</summary>
    public StranglerRouter(IConfiguration configuration, string basePath)
    {
        var overrideFile = configuration.GetValue<string>("Strangler:OverrideFile");
        var builder = new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddConfiguration(configuration);
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            // 相对路径按基准目录解析，确保 FileSystemWatcher 监听到变更
            var fullPath = Path.IsPathRooted(overrideFile)
                ? overrideFile
                : Path.Combine(basePath, overrideFile);
            if (File.Exists(fullPath))
            {
                builder.AddJsonFile(fullPath, optional: true, reloadOnChange: true);
            }
        }
        _root = builder.Build();
        _current = Build(_root);
        _reloadRegistration = ChangeToken.OnChange(_root.GetReloadToken, () => _current = Build(_root));
    }

    public StranglerSnapshot Current => _current;

    public IChangeToken GetReloadToken() => _root.GetReloadToken();

    private static StranglerSnapshot Build(IConfiguration configuration)
    {
        var section = configuration.GetSection("Strangler");
        var options = section.Get<StranglerOptions>() ?? new StranglerOptions();

        var modules = new Dictionary<string, TargetStack>(StringComparer.OrdinalIgnoreCase);
        foreach (var (prefix, stack) in options.Modules)
        {
            modules[StranglerSnapshot.Normalize(prefix)] = stack;
        }

        return new StranglerSnapshot(
            options.KillSwitch,
            options.DotNetEnabled,
            options.JavaCluster,
            options.DotNetCluster,
            options.OverrideFile,
            modules,
            section.GetReloadToken());
    }

    public void Dispose()
    {
        _reloadRegistration.Dispose();
        if (_root is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}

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
