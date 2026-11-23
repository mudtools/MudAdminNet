namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱消息环境值（AsyncLocal）：派发器在 <c>IPublisher.Publish</c> 前安装当前 outbox 行 ID，
/// 消费侧据此做幂等（Inbox）。普通进程内发布没有该环境值，幂等逻辑自动跳过。
/// <see cref="IsInsideConsumer"/> 标记"当前正在执行 Outbox 消费者"：消费者内部再次直接发布
/// 不清算独立消息，应复用外层事务与外层 Inbox 去重，不再单独包装。
/// 恢复语义与 <c>AggregateEventRegistry</c> 一致：用 <see cref="BeginScope"/> 的返回值 Dispose 还原。
/// </summary>
public static class OutboxMessageContext
{
    private static readonly AsyncLocal<long?> Ambient = new();
    private static readonly AsyncLocal<bool> InConsumer = new();

    /// <summary>当前正在派发的发件箱行 ID；非 Outbox 派发路径为 null</summary>
    public static long? CurrentMessageId => Ambient.Value;

    /// <summary>是否正在执行 Outbox 消费者（消费者内部的直接发布不再单独去重）</summary>
    public static bool IsInsideConsumer => InConsumer.Value;

    /// <summary>安装消息 ID 并进入新的派发上下文，返回还原作用域（务必 Dispose）</summary>
    public static IDisposable BeginScope(long messageId)
    {
        var previous = Ambient.Value;
        var previousInConsumer = InConsumer.Value;
        Ambient.Value = messageId;
        // 新的顶层/嵌套 Outbox 派发都应重新启用 Inbox；消费者内部的直接发布不经过这里
        InConsumer.Value = false;
        return new Scope(previous, previousInConsumer);
    }

    /// <summary>标记进入消费者执行（只允许幂等发布器调用）</summary>
    internal static IDisposable EnterConsumer()
    {
        var previous = InConsumer.Value;
        InConsumer.Value = true;
        return new ConsumerScope(previous);
    }

    private sealed class Scope(long? previous, bool previousInConsumer) : IDisposable
    {
        public void Dispose()
        {
            Ambient.Value = previous;
            InConsumer.Value = previousInConsumer;
        }
    }

    private sealed class ConsumerScope(bool previous) : IDisposable
    {
        public void Dispose() => InConsumer.Value = previous;
    }
}
