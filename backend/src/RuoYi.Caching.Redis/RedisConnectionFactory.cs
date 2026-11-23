using RuoYi.SharedKernel.Options;

using StackExchange.Redis;

namespace RuoYi.Infrastructure.Caching;

/// <summary>
/// Redis 连接参数构造的唯一入口（docs/config-audit-remediation-plan.md T-10）：
/// 库号只认 <see cref="RedisOptions.Database"/>，即使连接串里带了 <c>defaultDatabase</c> 也以配置为准，
/// 避免"业务缓存与 HybridCache L2 落在不同库"这类静默分裂。
/// </summary>
public static class RedisConnectionFactory
{
    /// <summary>解析连接串并强制覆盖库号</summary>
    public static ConfigurationOptions Build(RedisOptions options)
    {
        var configuration = ConfigurationOptions.Parse(options.Configuration);
        configuration.DefaultDatabase = options.Database;
        // 缓存监控页要读 INFO / commandstats，StackExchange.Redis 默认把这些命令按 admin 命令拦截
        // （AllowAdmin=false 时抛 "This operation is not available unless admin mode is enabled"）。
        // 这里只解除客户端门禁，不改变服务端 ACL；本项目不主动发送 CONFIG/SHUTDOWN 等写型 admin 命令。
        configuration.AllowAdmin = true;
        return configuration;
    }
}
