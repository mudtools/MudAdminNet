namespace RuoYi.Infrastructure.Persistence.Outbox;

/// <summary>
/// 发件箱消息环境值（AsyncLocal）：派发器在 <c>IPublisher.Publish</c> 前安装当前 outbox 行 ID，
/// 消费侧据此做幂等（Inbox）。普通进程内发布没有该环境值，幂等逻辑自动跳过。
/// 恢复语义与 <c>AggregateEventRegistry</c> 一致：用 <see cref="BeginScope"/> 的返回值 Dispose 还原外层值。
/// </summary>
public static class OutboxMessageContext
{
    private static readonly AsyncLocal<long?> Ambient = new();

    /// <summary>当前正在派发的发件箱行 ID；非 Outbox 派发路径为 null</summary>
    public static long? CurrentMessageId => Ambient.Value;

    /// <summary>安装消息 ID，返回还原作用域（务必 Dispose）</summary>
    public static IDisposable BeginScope(long messageId)
    {
        var previous = Ambient.Value;
        Ambient.Value = messageId;
        return new Scope(previous);
    }

    private sealed class Scope(long? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
