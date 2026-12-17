using Microsoft.Extensions.Logging;

using MudAdmin.Caching.Redis;

namespace MudAdmin.Install;

/// <summary>
/// 安装期缓存探测：只做连通性与一次 PING，不切换库、不改变连接参数规则；
/// 异常按中文原因与建议归类（实现委托给缓存适配器内的 <see cref="RedisProbe"/>）。
/// </summary>
public sealed partial class RedisProbe(ILogger<RedisProbe> logger) : IRedisProbe
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public async Task<RedisProbeResult> ProbeAsync(RedisSpec redis, CancellationToken cancellationToken)
    {
        try
        {
            return await Caching.Redis.RedisProbe.ProbeAsync(
                InstallConnectionString.BuildRedisConfiguration(redis), ProbeTimeout, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogProbeFailed(logger, ex, redis.Host, redis.Port, redis.Database);
            return Caching.Redis.RedisProbe.Classify(ex);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "缓存探测异常：{Host}:{Port} 库={Database}")]
        public static partial void LogProbeFailed(ILogger logger, Exception exception, string host, int port,
            int database);
    }
}
