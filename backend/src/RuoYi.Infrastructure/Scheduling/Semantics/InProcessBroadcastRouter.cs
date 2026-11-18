using RuoYi.Api.Contracts.Scheduling;

namespace RuoYi.Infrastructure.Scheduling.Semantics;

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