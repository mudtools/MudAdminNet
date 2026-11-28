namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// 发布/订阅总线端口（对应源 RedisUtils.publish/subscribe）。
/// 通道负载为字符串，序列化由调用方负责（统一 camelCase JSON，避免把 Redis 客户端类型带入契约层）。
/// 实现位于 Infrastructure.Caching（StackExchange.Redis ISubscriber）。
/// </summary>
public interface IPubSubBus
{
    /// <summary>发布消息到通道</summary>
    Task PublishAsync(string channel, string payload, CancellationToken ct = default);

    /// <summary>
    /// 订阅通道（对应源 RedisUtils.subscribe；回调在 Redis 订阅线程触发，须自行处理并发/异常）。
    /// 同一通道重复订阅会替换为最新处理机，调用方无需自行去重。
    /// </summary>
    Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
        CancellationToken ct = default);
}