namespace RuoYi.Infrastructure.Scheduling.Semantics;

/// <summary>
/// 广播语义端口（对应源端 SnailJob 广播任务，docs §5.7）：
/// Quartz 集群中 cron 触发器默认只在单实例执行，广播任务需要通过 fanout 触发全部实例。
/// 生产实现基于 RabbitMQ fanout exchange；开发/无 MQ 环境可注册进程内实现。
/// </summary>
public interface IBroadcastRouter
{
    /// <summary>向全部实例广播一个任务执行请求（fanout 语义）</summary>
    Task PublishAsync(BroadcastMessage message, CancellationToken ct = default);

    /// <summary>注册本实例的广播处理者（JobWorker 启动时注册执行器）</summary>
    IDisposable Subscribe(Func<BroadcastMessage, CancellationToken, Task> handler);
}

/// <summary>广播消息载体（对齐源端 JobArgs；jobParams + 执行器名）</summary>
public sealed record BroadcastMessage(string ExecutorName, string? JobParams, string? WfContext);

/// <summary>
/// 进程内广播实现（开发/单机）：直接将消息派发给所有已注册的本地处理者。
/// 生产应替换为 RabbitMqBroadcastRouter（fanout exchange + 每实例唯一队列）。
/// </summary>
public sealed class InProcessBroadcastRouter : IBroadcastRouter
{
    private readonly object _gate = new();
    private readonly List<Func<BroadcastMessage, CancellationToken, Task>> _handlers = [];

    public async Task PublishAsync(BroadcastMessage message, CancellationToken ct = default)
    {
        Func<BroadcastMessage, CancellationToken, Task>[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _handlers];
        }

        // 进程内广播：并行派发（fanout 语义最接近进程内实现）
        await Task.WhenAll(snapshot.Select(h => h(message, ct)));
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

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        public void Dispose() => unsubscribe();
    }
}