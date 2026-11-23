using MudAdmin.Persistence.FreeSql.Persistence.Outbox;

namespace MudAdmin.Persistence.FreeSql.Persistence.Inbox;

/// <summary>
/// 收件箱服务：判断/登记"当前发件箱消息 + 当前 Handler"是否已处理。
/// 必须在 Handler 的同一事务内登记（<see cref="IdempotentNotificationPublisher"/> 已保证）；
/// 无 Outbox 环境值（普通进程内发布）时直接放行，不做去重。
/// </summary>
public sealed class EventInbox(IFreeSql fsql)
{
    /// <summary>事务外快速判断（用于重复投递免开事务；最终仍以唯一键为准）</summary>
    public Task<bool> IsProcessedAsync(string handlerName, CancellationToken ct)
    {
        var messageId = OutboxMessageContext.CurrentMessageId;
        if (messageId is null)
        {
            return Task.FromResult(false);
        }
        return fsql.Select<EventInboxEntry>()
            .AnyAsync(a => a.MessageId == messageId.Value && a.HandlerName == handlerName, ct);
    }

    /// <summary>抢占处理权：返回 true 表示应继续执行；false 表示已处理过、应跳过</summary>
    public async Task<bool> TryBeginAsync(string handlerName, CancellationToken ct)
    {
        var messageId = OutboxMessageContext.CurrentMessageId;
        if (messageId is null)
        {
            return true;
        }

        try
        {
            // 直接插入，以唯一键作为并发裁决；避免"先查后插 + 冲突后再查"
            // 在 MySQL 可重复读快照下看不到并发已提交行的不确定行为
            await fsql.Insert(new EventInboxEntry
            {
                MessageId = messageId.Value,
                HandlerName = handlerName,
                ProcessedAt = DateTime.UtcNow
            }).ExecuteAffrowsAsync(ct);
            return true;
        }
        catch (Exception ex) when (IsDuplicateKey(ex))
        {
            return false;
        }
    }

    private static bool IsDuplicateKey(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key value violates unique constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("1062", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
