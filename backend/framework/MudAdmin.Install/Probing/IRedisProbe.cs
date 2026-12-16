using MudAdmin.Caching.Redis;

namespace MudAdmin.Install;

/// <summary>缓存探针端口（实现委托给缓存适配器内的 <see cref="RedisProbe"/>）。</summary>
public interface IRedisProbe
{
    /// <summary>按安装参数拼出的连接串执行 PING，异常归类为中文提示。</summary>
    Task<RedisProbeResult> ProbeAsync(RedisSpec redis, CancellationToken cancellationToken);
}
