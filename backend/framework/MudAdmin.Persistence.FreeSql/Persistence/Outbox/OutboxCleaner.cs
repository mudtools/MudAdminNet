using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱清理器（docs/需求说明-01-系统基础设施.md Outbox 章）：
/// 按保留期分批删除已发布 / 死信发件箱行与过期收件箱行，由中继按低频间隔调用。
/// 在线派发状态机见 <see cref="OutboxDispatcher"/>；两类共享 DomainEventOutboxEntry 的状态常量。
/// </summary>
public sealed partial class OutboxCleaner(
    IFreeSql fsql,
    IOptions<DomainEventOutboxOptions> options,
    ILogger<OutboxCleaner> logger)
{
    private readonly DomainEventOutboxOptions _options = options.Value;

    /// <summary>清理过期行：已发布按 RetentionDays、死信按 DeadRetentionDays（由中继按间隔调用）</summary>
    public async Task CleanupAsync(CancellationToken ct = default)
    {
        var publishedBefore = DateTime.UtcNow.AddDays(-Math.Max(1, _options.RetentionDays));
        var deadBefore = DateTime.UtcNow.AddDays(-Math.Max(1, _options.DeadRetentionDays));
        // 收件箱必须覆盖死信可人工重放的窗口：至少比死信保留期多 7 天
        var inboxRetention = Math.Max(_options.InboxRetentionDays,
            Math.Max(_options.RetentionDays, _options.DeadRetentionDays) + 7);
        var inboxBefore = DateTime.UtcNow.AddDays(-Math.Max(1, inboxRetention));

        var published = await PurgeOutboxAsync(true, publishedBefore, ct);
        var dead = await PurgeOutboxAsync(false, deadBefore, ct);
        var inbox = await PurgeInboxAsync(inboxBefore, ct);

        if (published + dead + inbox > 0)
        {
            Log.LogInformation1(logger, published, dead, inbox);
        }
    }

    /// <summary>分批删除过期发件箱行，避免一次性大删除长时间持锁</summary>
    private async Task<int> PurgeOutboxAsync(bool published, DateTime before, CancellationToken ct)
    {
        var batch = Math.Max(1, _options.CleanupBatchSize);
        var total = 0;
        while (true)
        {
            var ids = published
                ? await fsql.Select<DomainEventOutboxEntry>()
                    .Where(a => a.Status == DomainEventOutboxEntry.Published
                                && a.PublishedAt != null && a.PublishedAt < before)
                    .OrderBy(a => a.Id).Limit(batch)
                    .ToListAsync(a => a.Id, ct)
                : await fsql.Select<DomainEventOutboxEntry>()
                    .Where(a => a.Status == DomainEventOutboxEntry.Dead && a.CreatedAt < before)
                    .OrderBy(a => a.Id).Limit(batch)
                    .ToListAsync(a => a.Id, ct);

            if (ids.Count == 0)
            {
                break;
            }
            var deleted = await fsql.Delete<DomainEventOutboxEntry>()
                .Where(a => ids.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
            total += deleted;
            if (deleted == 0 || ids.Count < batch)
            {
                break;
            }
        }
        return total;
    }

    /// <summary>分批删除过期收件箱行（按 message_id 集合删除，涵盖该消息的全部 Handler）</summary>
    private async Task<int> PurgeInboxAsync(DateTime before, CancellationToken ct)
    {
        var batch = Math.Max(1, _options.CleanupBatchSize);
        var total = 0;
        while (true)
        {
            var messageIds = await fsql.Select<Inbox.EventInboxEntry>()
                .Where(a => a.ProcessedAt < before)
                .Limit(batch)
                .ToListAsync(a => a.MessageId, ct);

            if (messageIds.Count == 0)
            {
                break;
            }
            var deleted = await fsql.Delete<Inbox.EventInboxEntry>()
                .Where(a => a.ProcessedAt < before && messageIds.Contains(a.MessageId))
                .ExecuteAffrowsAsync(ct);
            total += deleted;
            if (deleted == 0 || messageIds.Count < batch)
            {
                break;
            }
        }
        return total;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "发件箱清理完成：已发布 {Published} 条、死信 {Dead} 条、收件箱 {Inbox} 条")]
        public static partial void LogInformation1(ILogger logger, int published, int dead, int inbox);
    }
}
