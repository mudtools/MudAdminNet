using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Broadcast;

/// <summary>
/// 广播路由的订阅登记基类：统一处理器列表与退订句柄；子类只负责消息投递
/// （进程内直接派发 / RabbitMQ fanout）。
/// </summary>
public abstract class BroadcastRouterBase : IBroadcastRouter
{
    private protected readonly object Gate = new();
    private protected readonly List<Func<BroadcastMessage, CancellationToken, Task>> Handlers = [];

    public abstract Task PublishAsync(BroadcastMessage message, CancellationToken ct = default);

    public IDisposable Subscribe(Func<BroadcastMessage, CancellationToken, Task> handler)
    {
        lock (Gate)
        {
            Handlers.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (Gate)
            {
                Handlers.Remove(handler);
            }
        });
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        public void Dispose() => unsubscribe();
    }
}
