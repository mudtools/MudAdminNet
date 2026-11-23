using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// RabbitMQ fanout 广播路由（生产实现，对应 docs §5.7）：替换 <see cref="InProcessBroadcastRouter"/>。
/// 语义：所有实例消费同一 fanout exchange，每实例一个独占队列（{QueuePrefix}.{InstanceId}）。
/// - cron/管理端触发广播任务 → Quartz 单实例执行根触发的 Job → PublishAsync 发 fanout
/// - 各实例 BroadcastSubscriptionService 从各自队列收到消息 → 触发本实例执行器
/// - 断线自动重连：后台任务监听连接关闭事件，按固定间隔重建连接/队列/消费者
/// 启动顺序：本服务先行启动（IHostedService 注册靠前）建立连接与队列，再启动广播订阅服务。
/// </summary>
public sealed partial class RabbitMqBroadcastRouter(
    IOptions<SchedulingOptions> scheduling,
    ILogger<RabbitMqBroadcastRouter> logger) : IBroadcastRouter, IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>广播连接参数：单一绑定点在 SchedulingOptions.Broadcast（配置节 Scheduling:Broadcast）</summary>
    private BroadcastRabbitMqOptions options => scheduling.Value.Broadcast;

    private readonly object _gate = new();
    private readonly List<Func<BroadcastMessage, CancellationToken, Task>> _handlers = [];

    /// <summary>重连唤醒信号：连接意外关闭时释放，让重连循环立即重试（而非等满轮询间隔）</summary>
    private readonly SemaphoreSlim _reconnectSignal = new(0);

    private IConnection? _connection;
    private IChannel? _publishChannel;
    private IChannel? _consumeChannel;
    private AsyncEventingBasicConsumer? _consumer;
    private string _consumerTag = "";
    private CancellationTokenSource? _reconnectCts;
    private volatile bool _stopping;

    /// <summary>连接就绪（健康检查用）：连接打开且发布通道可用；不另建探测连接</summary>
    public bool IsConnected
    {
        get
        {
            lock (_gate)
            {
                return _connection is { IsOpen: true } && _publishChannel is { IsClosed: false };
            }
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _reconnectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // 首次连接阻塞启动：广播任务依赖 MQ 可达，启动即失败优于静默无广播
        await EnsureConnectedAsync(_reconnectCts.Token);
        _ = ReconnectLoopAsync(_reconnectCts.Token);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping = true;
        _reconnectCts?.Cancel();
        try
        {
            _consumeChannel?.Dispose();
            _publishChannel?.Dispose();
            _connection?.Dispose();
        }
        catch (Exception ex)
        {
            Log.LogDebug1(logger, ex);
        }

        lock (_gate)
        {
            _handlers.Clear();
        }

        _reconnectSignal.Dispose();
        return Task.CompletedTask;
    }

    #region IBroadcastRouter

    public async Task PublishAsync(BroadcastMessage message, CancellationToken ct = default)
    {
        IChannel channel;
        lock (_gate)
        {
            channel = _publishChannel ?? throw new InvalidOperationException("广播路由尚未就绪（连接未建立）");
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        await channel.BasicPublishAsync(
            options.ExchangeName,
            routingKey: string.Empty,
            mandatory: false,
            new BasicProperties { ContentType = "application/json", DeliveryMode = DeliveryModes.Persistent },
            body,
            ct);
    }

    public IDisposable Subscribe(Func<BroadcastMessage, CancellationToken, Task> handler)
    {
        lock (_gate)
        {
            _handlers.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (_gate)
            {
                _handlers.Remove(handler);
            }
        });
    }

    #endregion

    #region 连接生命周期

    private async Task RunAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            HostName = options.HostName,
            Port = options.Port,
            VirtualHost = options.VirtualHost,
            UserName = options.UserName,
            Password = options.Password,
            AutomaticRecoveryEnabled = false // 自研重连控制
        };

        var connection = await factory.CreateConnectionAsync(ct);
        connection.ConnectionShutdownAsync += OnConnectionShutdownAsync;
        var publishChannel = await connection.CreateChannelAsync(cancellationToken: ct);
        var consumeChannel = await connection.CreateChannelAsync(cancellationToken: ct);
        lock (_gate)
        {
            _connection = connection;
            _publishChannel = publishChannel;
            _consumeChannel = consumeChannel;
        }

        // fanout exchange：持久化、不自动删除；队列为每实例独占（autoDelete，实例退出即清理）
        var brokerOptions = options;
        await consumeChannel.ExchangeDeclareAsync(
            brokerOptions.ExchangeName, "fanout",
            durable: true, autoDelete: false, arguments: null, passive: false, noWait: false, ct);

        var queueName = $"{brokerOptions.QueuePrefix}.{scheduling.Value.InstanceId}";
        await consumeChannel.QueueDeclareAsync(
            queueName, durable: false, exclusive: true, autoDelete: true, arguments: null,
            passive: false, noWait: false, ct);
        await consumeChannel.QueueBindAsync(queueName, brokerOptions.ExchangeName, routingKey: string.Empty, null, false, ct);

        // 消费者：autoAck=true（广播任务由 cron 周期驱动，崩溃丢失可经下次触发补偿）
        _consumer = new AsyncEventingBasicConsumer(consumeChannel);
        _consumer.ReceivedAsync += OnReceivedAsync;
        _consumerTag = await consumeChannel.BasicConsumeAsync(
            queueName, autoAck: true, consumerTag: string.Empty, noLocal: false, exclusive: false,
            arguments: null, _consumer, ct);

        Log.LogInformation2(logger, brokerOptions.HostName, brokerOptions.Port, brokerOptions.VirtualHost, brokerOptions.ExchangeName, queueName);
    }

    private async Task OnReceivedAsync(object sender, BasicDeliverEventArgs args)
    {
        BroadcastMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<BroadcastMessage>(args.Body.Span, JsonOptions);
        }
        catch (JsonException ex)
        {
            Log.LogWarning3(logger, ex, Encoding.UTF8.GetString(args.Body.Span));
            return;
        }

        if (message is null)
        {
            return;
        }

        Func<BroadcastMessage, CancellationToken, Task>[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _handlers];
        }

        // 到点即发：同队列顺序消费，串行派发避免无序
        foreach (var handler in snapshot)
        {
            await handler(message, args.CancellationToken);
        }
    }

    private async Task OnConnectionShutdownAsync(object sender, ShutdownEventArgs e)
    {
        if (_stopping)
        {
            return; // 主动停止：StopAsync 已自行清理
        }

        Log.LogWarning4(logger, e.ReplyCode, e.ReplyText);
        await CleanupConnectionAsync();

        // 释放重连信号：让 ReconnectLoopAsync 立即重试，而不是等满轮询间隔。
        // 注意：这里不能取消 _reconnectCts —— 那是重连循环共享的 CancellationToken，取消会把循环一起终止。
        try
        {
            _reconnectSignal.Release();
        }
        catch (ObjectDisposedException)
        {
            // StopAsync 已释放信号量（如连接恰在停服瞬间关闭）
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken ct)
    {
        IChannel? publish;
        AsyncEventingBasicConsumer? consumerTag;
        lock (_gate)
        {
            publish = _publishChannel;
            consumerTag = _consumer;
        }

        if (publish is not null && !publish.IsClosed && consumerTag is not null)
        {
            return;
        }

        await RunAsync(ct);
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        while (!_stopping && !ct.IsCancellationRequested)
        {
            try
            {
                // 等待断线唤醒信号（连接关闭时立即重连），否则按配置间隔轮询自检；
                // 连接健康时 EnsureConnectedAsync 内部自检后直接返回
                _ = await _reconnectSignal.WaitAsync(
                    TimeSpan.FromSeconds(options.ReconnectIntervalSeconds), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return; // 宿主要求停止
            }
            catch (ObjectDisposedException)
            {
                return; // StopAsync 已释放信号量
            }

            try
            {
                await EnsureConnectedAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.LogWarning5(logger, ex, options.ReconnectIntervalSeconds);
            }
        }
    }

    private async Task CleanupConnectionAsync()
    {
        IChannel? publish;
        IChannel? consume;
        IConnection? connection;
        lock (_gate)
        {
            publish = _publishChannel;
            consume = _consumeChannel;
            connection = _connection;
            _publishChannel = null;
            _consumeChannel = null;
            _connection = null;
        }

        if (publish is not null)
        {
            await publish.DisposeAsync();
        }

        if (consume is not null)
        {
            await consume.DisposeAsync();
        }

        if (connection is not null)
        {
            // 退订关闭事件，避免 Cleanup 触发的关闭再次进入重连流程（退订同一方法组即可精确匹配）
            connection.ConnectionShutdownAsync -= OnConnectionShutdownAsync;
            await connection.DisposeAsync();
        }
    }

    #endregion

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        public void Dispose() => unsubscribe();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "关闭广播路由连接时发生异常（可忽略）")]
        public static partial void LogDebug1(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "广播路由已连接：{Host}:{Port}/{VHost} exchange={Exchange} queue={Queue}")]
        public static partial void LogInformation2(ILogger logger, string host, int port, string vHost, string exchange, string queue);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播消息反序列化失败，已丢弃：{Raw}")]
        public static partial void LogWarning3(ILogger logger, JsonException exception, string raw);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播路由连接关闭：{ReplyCode} {ReplyText}，立即触发重连")]
        public static partial void LogWarning4(ILogger logger, ushort replyCode, string replyText);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播路由重连失败，{Interval}s 后重试")]
        public static partial void LogWarning5(ILogger logger, Exception exception, int interval);

    }
}