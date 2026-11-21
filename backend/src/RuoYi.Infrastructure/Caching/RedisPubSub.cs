using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Caching;

using StackExchange.Redis;

namespace RuoYi.Infrastructure.Caching;

/// <summary>
/// <see cref="IPubSubBus"/> 的 Redis 实现（对应源 RedisUtils.publish/subscribe）。
/// 复用宿主单一 IConnectionMultiplexer；负载为字符串，序列化由调用方负责（camelCase JSON）。
/// 订阅回调在 Redis 订阅线程触发，内部转后台任务执行以支持异步处理机。
/// </summary>
public sealed partial class RedisPubSub(
    IConnectionMultiplexer connection,
    ILogger<RedisPubSub> logger) : IPubSubBus
{
    // 延迟到首次真正发布/订阅才建立连接：Redis 尚未配置或不可用时不得让宿主启动失败，
    // 否则首次安装向导（此时缓存连接还没填）连 /install/* 都无法访问。
    private readonly Lazy<ISubscriber> _subscriber = new(() => connection.GetSubscriber());

    public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        => _subscriber.Value.PublishAsync(RedisChannel.Literal(channel), payload).WaitAsync(ct);

    public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
        CancellationToken ct = default)
    {
        _subscriber.Value.Subscribe(RedisChannel.Literal(channel), (ch, value) =>
        {
            if (value.IsNull || ct.IsCancellationRequested)
            {
                return;
            }

            var payload = value.ToString();
            _ = Task.Run(async () =>
            {
                try
                {
                    await handler(payload, ct);
                }
                catch (Exception ex)
                {
                    Log.LogError1(logger, ex, channel);
                }
            });
        });
        return Task.CompletedTask;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Redis 订阅处理失败：{Channel}")]
        public static partial void LogError1(ILogger logger, Exception exception, string channel);

    }
}