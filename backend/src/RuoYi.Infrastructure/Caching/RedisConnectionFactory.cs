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
        return configuration;
    }
}
