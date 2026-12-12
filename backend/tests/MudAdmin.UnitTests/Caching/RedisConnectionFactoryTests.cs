using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// Redis 连接参数构造：库号唯一来源 <c>Redis:Database</c>，
/// 即使连接串里带 <c>defaultDatabase</c> 也以配置为准，避免缓存与 HybridCache L2 落在不同库。
/// </summary>
public sealed class RedisConnectionFactoryTests
{
    [Fact]
    public void 连接串自带库号时应以配置库号为准()
    {
        var options = new RedisOptions
        {
            Configuration = "127.0.0.1:6379,defaultDatabase=9,abortConnect=false",
            Database = 3
        };

        var configuration = RedisConnectionFactory.Build(options);

        Assert.Equal(3, configuration.DefaultDatabase);
    }

    [Fact]
    public void 连接串未带库号时应写入配置库号()
    {
        var options = new RedisOptions
        {
            Configuration = "127.0.0.1:6379,password=letmein",
            Database = 5
        };

        var configuration = RedisConnectionFactory.Build(options);

        Assert.Equal(5, configuration.DefaultDatabase);
        Assert.Equal("letmein", configuration.Password);
        // 字面量地址解析为 IPEndPoint，主机名解析为 DnsEndPoint；两种都要能取到端口
        var port = configuration.EndPoints.Single() switch
        {
            System.Net.IPEndPoint ip => ip.Port,
            System.Net.DnsEndPoint dns => dns.Port,
            var other => throw new Xunit.Sdk.XunitException($"未预期的端点类型：{other.GetType()}")
        };
        Assert.Equal(6379, port);
    }

    [Fact]
    public void 未配置库号时应落到默认零号库()
    {
        var configuration = RedisConnectionFactory.Build(new RedisOptions { Configuration = "127.0.0.1:6379" });

        Assert.Equal(0, configuration.DefaultDatabase);
    }

    [Fact]
    public void 应始终允许admin命令以支撑缓存监控INFO()
    {
        // 缓存监控页依赖 INFO / commandstats；AllowAdmin=false 时 StackExchange.Redis 会在客户端直接拦截
        var configuration = RedisConnectionFactory.Build(new RedisOptions { Configuration = "127.0.0.1:6379" });
        Assert.True(configuration.AllowAdmin);

        // 连接串里写 allowAdmin=false 也不生效：本系统把 admin 门禁作为内置常量而非可调项
        var overridden = RedisConnectionFactory.Build(
            new RedisOptions { Configuration = "127.0.0.1:6379,allowAdmin=false" });
        Assert.True(overridden.AllowAdmin);
    }
}
