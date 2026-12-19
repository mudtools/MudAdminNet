using System.Text;
using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Platform.Scheduling.Broadcast;

/// <summary>
/// RabbitMQ fanout 广播路由（生产实现，对应 docs/需求说明-01-系统基础设施.md）：替换 <see cref="InProcessBroadcastRouter"/>。
/// 语义：所有实例消费同一 fanout exchange，每实例一个独占队列（{QueuePrefix}.{InstanceId}）。
/// - cron/管理端触发广播任务 → Quartz 单实例执行根触发的 Job → PublishAsync 发 fanout
/// - 各实例 BroadcastSubscriptionService 从各自队列收到消息 → 触发本实例执行器
/// 连接/重连/清理已收敛到 <see cref="RabbitMqConnectionManager"/>；本类只负责消息语义与处理器派发，
/// 并仍以 IHostedService 先行启动，保证订阅端拿到的是同一实例。
/// </summary>
public sealed partial class RabbitMqBroadcastRouter(
    RabbitMqConnectionManager connection,
    ILogger<RabbitMqBroadcastRouter> logger) : BroadcastRouterBase, IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    /// <summary>连接就绪转发给健康检查，路由层不另建判据</summary>
    public bool IsConnected => connection.IsConnected;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        connection.AttachMessageHandler(OnReceivedAsync);
        return connection.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await connection.StopAsync(cancellationToken);
        lock (Gate)
        {
            Handlers.Clear();
        }
    }

    #region IBroadcastRouter

    public override async Task PublishAsync(BroadcastMessage message, CancellationToken ct = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        await connection.PublishAsync(body, ct);
    }

    /// <summary>反序列化后串行派发：同队列顺序消费，逐处理器等待，避免乱序。</summary>
    private async Task OnReceivedAsync(ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        BroadcastMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<BroadcastMessage>(body.Span, JsonOptions);
        }
        catch (JsonException ex)
        {
            Log.LogWarning3(logger, ex, Encoding.UTF8.GetString(body.Span));
            return;
        }

        if (message is null)
        {
            return;
        }

        Func<BroadcastMessage, CancellationToken, Task>[] snapshot;
        lock (Gate)
        {
            snapshot = [.. Handlers];
        }

        foreach (var handler in snapshot)
        {
            await handler(message, ct);
        }
    }

    #endregion

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "广播消息反序列化失败，已丢弃：{Raw}")]
        public static partial void LogWarning3(ILogger logger, JsonException exception, string raw);
    }
}
