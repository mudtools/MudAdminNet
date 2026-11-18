using RuoYi.Infrastructure.Persistence.Outbox;

namespace RuoYi.Infrastructure.Persistence.Inbox;

/// <summary>
/// 收件箱服务：判断/登记"当前发件箱消息 + 当前 Handler"是否已处理。
/// 必须在 Handler 的同一事务内调用（基类 <see cref="IdempotentNotificationHandler{TNotification}"/> 已保证）；
/// 无 Outbox 环境值（普通进程内发布）时直接放行，不做去重。
/// </summary>
public sealed class EventInbox(IFreeSql fsql)
{
    /// <summary>抢占处理权：返回 true 表示应继续执行；false 表示已处理过、应跳过</summary>
    public async Task<bool> TryBeginAsync(string handlerName, CancellationToken ct)
    {
        var messageId = OutboxMessageContext.CurrentMessageId;
        if (messageId is null)
        {
            return true;
        }

        if (await ExistsAsync(messageId.Value, handlerName, ct))
        {
            return false;
        }

        try
        {
            await fsql.Insert(new EventInboxEntry
            {
                MessageId = messageId.Value,
                HandlerName = handlerName,
                ProcessedAt = DateTime.Now
            }).ExecuteAffrowsAsync(ct);
            return true;
        }
        catch (Exception)
        {
            // 并发投递：唯一键冲突说明另一方已抢占。仅当记录确实存在时吞掉，否则原样抛出
            if (await ExistsAsync(messageId.Value, handlerName, ct))
            {
                return false;
            }
            throw;
        }
    }

    private Task<bool> ExistsAsync(long messageId, string handlerName, CancellationToken ct)
        => fsql.Select<EventInboxEntry>()
            .AnyAsync(a => a.MessageId == messageId && a.HandlerName == handlerName, ct);
}
