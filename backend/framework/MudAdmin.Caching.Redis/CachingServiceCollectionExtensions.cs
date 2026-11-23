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
public static partial class CachingServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminRedis(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RedisOptions>(configuration.GetSection("Redis"));
        services.AddSingleton<IConnectionMultiplexer>(sp => LazyConnection.Create(() =>
        {
            var redisOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RedisOptions>>().Value;
            // 首次安装时缓存连接还没填：只在使用缓存能力时才给出可读提示，
            // 允许宿主正常启动，安装向导才能通过 /install/* 完成配置。
            if (!redisOptions.IsConfigured)
            {
                throw new InvalidOperationException(
                    "尚未配置缓存连接（Redis:Configuration）：请完成首次安装向导，或由运维在部署配置中填写");
            }

            // 库号唯一来源 Redis:Database（连接串里的 defaultDatabase 会被覆盖），启动打印生效值便于排障
            var redisLogger = sp.GetService<ILoggerFactory>()?.CreateLogger("MudAdmin.Caching.Redis");
            if (redisLogger is not null)
            {
                Log.RedisDatabaseInEffect(redisLogger, redisOptions.Database);
            }

            return ConnectionMultiplexer.Connect(RedisConnectionFactory.Build(redisOptions));
        }));
        services.AddSingleton<RedisService>();
        services.AddSingleton<ICacheStore>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IDistributedLock>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IAtomicScript>(sp => sp.GetRequiredService<RedisService>());
        // 发布/订阅总线（SSE 推送跨节点广播：主题 global:message）
        services.AddSingleton<IPubSubBus, RedisPubSub>();
        // 监控专用端口（键枚举/INFO/DBSIZE）；业务侧不注入，避免拿到键空间扫描能力
        services.AddSingleton<ICacheAdmin, RedisCacheAdmin>();
        services.AddMemoryCache();
        // 二级缓存（L1 内存 + L2 IDistributedCache，宿主注册 Redis backplane 后自动接入）：
        // 数据权限部门子树等读多写少场景使用；TryAdd 语义，宿主重复注册无副作用
        services.AddHybridCache();
        services.AddSingleton<IRateLimiter, RedisRateLimiter>();

        // 就绪探针：Redis 可用性
        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);

        return services;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Redis 连接生效库号：{Database}（来源：Redis:Database）")]
        public static partial void RedisDatabaseInEffect(ILogger logger, int database);
    }
}
