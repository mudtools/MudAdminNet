using System.Collections.Concurrent;

using MudAdmin.Api.Contracts.Caching;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// <see cref="IPubSubBus"/> 的 Redis 实现。
/// 复用宿主单一 IConnectionMultiplexer（经 Lazy 桥取用，避开与连接持有者的构造环）；负载为字符串，序列化由调用方负责（camelCase JSON）。
/// 订阅回调在 Redis 订阅线程触发，内部转后台任务执行以支持异步处理机。
/// 连接被热替换后由 <see cref="OnConnectionSwappedAsync"/> 重放已登记的订阅
/// （订阅绑定在具体连接上，换连接后旧订阅随旧连接一起失效）。
/// </summary>
public sealed partial class RedisPubSub(Lazy<IConnectionMultiplexer> connection, ILogger<RedisPubSub> logger)
    : IPubSubBus, IConnectionSwappedHandler
{
    /// <summary>已登记的订阅：重连后按此表重放（同频道重复登记覆盖为最新处理机）</summary>
    private readonly ConcurrentDictionary<string, Subscription> _subscriptions = new(StringComparer.Ordinal);

    private readonly Lock _gate = new();

    // 延迟到首次真正发布/订阅才建立连接：Redis 尚未配置或不可用时不得让宿主启动失败，
    // 否则首次安装向导（此时缓存连接还没填）连 /install/* 都无法访问。
    private ISubscriber? _subscriber;

    private ISubscriber Subscriber
    {
        get
        {
            if (_subscriber is { } existing)
            {
                return existing;
            }

            lock (_gate)
            {
                return _subscriber ??= connection.Value.GetSubscriber();
            }
        }
    }

    public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        => Subscriber.PublishAsync(RedisChannel.Literal(channel), payload).WaitAsync(ct);

    public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
        CancellationToken ct = default)
    {
        _subscriptions[channel] = new Subscription(handler, ct);
        SubscribeCore(channel);
        return Task.CompletedTask;
    }

    /// <summary>连接已替换：丢弃旧订阅器并按登记表重新订阅。</summary>
    public Task OnConnectionSwappedAsync(CancellationToken ct)
    {
        ISubscriber? previous;
        lock (_gate)
        {
            previous = _subscriber;
            _subscriber = null;
        }

        if (previous is not null)
        {
            previous.UnsubscribeAll();
        }

        foreach (var channel in _subscriptions.Keys)
        {
            SubscribeCore(channel);
        }

        return Task.CompletedTask;
    }

    private void SubscribeCore(string channel)
    {
        if (!_subscriptions.TryGetValue(channel, out var subscription))
        {
            return;
        }

        var subscriber = Subscriber;
        var redisChannel = RedisChannel.Literal(channel);
        subscriber.Unsubscribe(redisChannel);
        subscriber.Subscribe(redisChannel, (_, value) => Dispatch(channel, subscription, value));
    }

    private void Dispatch(string channel, Subscription subscription, RedisValue value)
    {
        if (value.IsNull || subscription.Ct.IsCancellationRequested)
        {
            return;
        }

        var payload = value.ToString();
        _ = Task.Run(async () =>
        {
            try
            {
                await subscription.Handler(payload, subscription.Ct);
            }
            catch (Exception ex)
            {
                Log.LogError1(logger, ex, channel);
            }
        });
    }

    /// <summary>频道订阅登记项（处理机 + 订阅方取消令牌）</summary>
    private sealed record Subscription(Func<string, CancellationToken, Task> Handler, CancellationToken Ct);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Redis 订阅处理失败：{Channel}")]
        public static partial void LogError1(ILogger logger, Exception exception, string channel);

    }
}
