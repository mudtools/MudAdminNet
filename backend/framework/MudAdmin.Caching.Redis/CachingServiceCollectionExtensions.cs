using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// Redis 适配器装配：单一连接多路复用 + 缓存/锁/原子脚本/发布订阅/限流语义端口。
/// 连接按需建立，未配置时进程仍可启动（首次安装向导需要）。
/// </summary>
public static class CachingServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminRedis(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RedisOptions>(configuration.GetSection("Redis"));
        // 连接持有者：唯一实例由 RedisConnectionReloader 创建（懒连接），并作为热替换入口暴露给组合根。
        // 首次安装时缓存连接还没填：只在真正使用缓存能力时才抛可读提示，宿主仍可启动到安装向导。
        services.AddSingleton<RedisConnectionReloader>();
        // 懒访问桥：IConnectionSwappedHandler 实现者与 RedisConnectionReloader 互相依赖（后者构造注入处理器集合），
        // 若处理器直接注入 IConnectionMultiplexer 会经本注册项回溯到持有者而形成构造环。
        // 统一先解析 Lazy，由真正使用连接的代码在运行时取 Value（此刻持有者已构造完成）。
        services.AddSingleton(sp => new Lazy<IConnectionMultiplexer>(
            () => sp.GetRequiredService<RedisConnectionReloader>().Connection));
        services.AddSingleton<IConnectionMultiplexer>(sp => sp.GetRequiredService<Lazy<IConnectionMultiplexer>>().Value);
        services.AddSingleton<IRedisConnectionReloader>(sp => sp.GetRequiredService<RedisConnectionReloader>());
        services.AddSingleton<RedisService>();
        services.AddSingleton<ICacheStore>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IDistributedLock>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IAtomicScript>(sp => sp.GetRequiredService<RedisService>());
        // 发布/订阅总线（SSE 推送跨节点广播：主题 global:message）
        // 同时登记为连接重连处理器：换连接后按已登记频道重放订阅（订阅绑定在具体连接上）
        services.AddSingleton<RedisPubSub>();
        services.AddSingleton<IPubSubBus>(sp => sp.GetRequiredService<RedisPubSub>());
        services.AddSingleton<IConnectionSwappedHandler>(sp => sp.GetRequiredService<RedisPubSub>());
        // 监控专用端口（键枚举/INFO/DBSIZE）；业务侧不注入，避免拿到键空间扫描能力
        services.AddSingleton<ICacheAdmin, RedisCacheAdmin>();
        services.AddMemoryCache();
        // 二级缓存（L1 内存 + L2 IDistributedCache，宿主注册 Redis backplane 后自动接入）：
        // 数据权限部门子树等读多写少场景使用；TryAdd 语义，宿主重复注册无副作用
        services.AddHybridCache();
        services.AddSingleton<IDistributedCache, RedisDistributedCache>();
        services.AddSingleton<IRateLimiter, RedisRateLimiter>();

        // 就绪探针：Redis 可用性
        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);

        return services;
    }
}
