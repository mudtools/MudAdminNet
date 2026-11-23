namespace MudAdmin.Persistence.FreeSql.Persistence.Inbox;

/// <summary>
/// 消费者收件箱（Inbox）：记录"某条发件箱消息已被某个 Handler 处理"，
/// 与消费副作用同事务写入；重复投递时唯一键冲突即跳过，实现消费侧幂等。
/// 复合主键：(message_id, handler_name)。
/// </summary>
public sealed class EventInboxEntry
{
    /// <summary>发件箱行 ID（OutboxMessageContext.CurrentMessageId）</summary>
    public long MessageId { get; set; }

    /// <summary>处理器稳定标识（类型 FullName）</summary>
    public string HandlerName { get; set; } = string.Empty;

    /// <summary>处理完成时间（UTC，仅展示/清理用）</summary>
    public DateTime ProcessedAt { get; set; }
}
