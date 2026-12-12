using System.Collections.Concurrent;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Messaging;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱派发器（docs/需求说明-01-系统基础设施.md Outbox 章）：
/// 条件更新抢占（status + next_attempt_at + 租约）→ 反序列化 → IPublisher.Publish
/// →（标记 <see cref="IIntegrationEvent"/> 的事件）IIntegrationEventTransport 跨进程投递 → 标记状态。
/// 多实例经行级租约互斥；派发失败只更新行状态并记日志，绝不反向影响已提交业务。
/// 语义为"至少一次"，消费者需保持幂等。
/// 传输层未注册（null）时为零行为变化：集成事件同样只做进程内分发。
/// 多执行端拆分后（JobWorker/AiWorker 关闭中继、只登记部分模块的 Handler）：
/// 本进程对该通知类型零消费者时**不抢占/释放租约并保留 Pending**，留给有消费者的实例处理，
/// 避免"抢到行→无人处理→标记已派发"的事件永久丢失（见 docs/design/JobWorker执行端拆分方案 §4.5/§9.6）。
/// </summary>
public sealed partial class DomainEventOutboxDispatcher(
    IFreeSql fsql,
    IPublisher publisher,
    IOptions<DomainEventOutboxOptions> options,
    ILogger<DomainEventOutboxDispatcher> logger,
    IIntegrationEventTransport? integrationTransport = null,
    IServiceProvider? services = null)
{
    private readonly DomainEventOutboxOptions _options = options.Value;

    /// <summary>通知类型 → 本进程是否注册了消费者（注册表构建后不变，按类型缓存）</summary>
    private readonly ConcurrentDictionary<Type, bool> _consumerCache = new();

    private readonly IServiceProvider? _services = services;

    /// <summary>本实例派发者标识（进程号 + GUID，长度 ≤ 64）</summary>
    private readonly string _owner = $"{Environment.ProcessId}-{Guid.NewGuid():N}";

    /// <summary>本进程是否注册了该通知类型的消费者（与 Publish 内部同一解析方式，无额外副作用）。
    /// 未注入 <see cref="IServiceProvider"/> 时（仅单元测试直接构造）退回原有「总是发布」语义。</summary>
    private bool HasConsumers(Type notificationType)
    {
        if (_services is null)
        {
            return true;
        }

        return _consumerCache.GetOrAdd(notificationType, static (type, provider) =>
            provider.GetServices(typeof(INotificationHandler<>).MakeGenericType(type)).Any(), _services);
    }

    /// <summary>提交后立即派发指定行（失败保留 pending，交由中继重试）</summary>
    public async Task DispatchAsync(IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return;
        }

        // 立即派发不应无限占用请求线程：默认 30s 超时后行保持 pending，由中继重试（Inbox 保证不重复消费）
        using var timeoutCts = _options.ImmediateDispatchTimeoutSeconds > 0
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : null;
        if (timeoutCts is not null)
        {
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.ImmediateDispatchTimeoutSeconds));
        }
        var token = timeoutCts?.Token ?? ct;

        try
        {
            foreach (var id in ids)
            {
                // 每行独立取当前时间：避免慢消费者导致后续行租约基准过旧
                if (await TryClaimAsync(id, token))
                {
                    await DispatchRowAsync(id, token);
                }
            }
        }
        catch (Exception ex)
        {
            // 立即派发失败不影响已提交业务；行仍为 pending，中继会重试
            Log.LogError1(logger, ex);
        }
    }

    /// <summary>中继单轮：处理到期的待派发行</summary>
    public async Task DispatchPendingAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var pending = await fsql.Select<DomainEventOutboxEntry>()
            .Where(a => a.Status == DomainEventOutboxEntry.Pending)
            .CountAsync(ct);
        MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxPending(pending);

        var rows = await fsql.Select<DomainEventOutboxEntry>()
            .Where(a => a.Status == DomainEventOutboxEntry.Pending
                        && (a.NextAttemptAtUnixMs == null || a.NextAttemptAtUnixMs <= now)
                        && (a.LockedUntilUnixMs == null || a.LockedUntilUnixMs < now))
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, _options.BatchSize))
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            // 逐行超时：单个消费者卡死不能阻塞整轮中继；超时行按失败退避
            using var rowCts = _options.RowDispatchTimeoutSeconds > 0
                ? CancellationTokenSource.CreateLinkedTokenSource(ct)
                : null;
            if (rowCts is not null)
            {
                rowCts.CancelAfter(TimeSpan.FromSeconds(_options.RowDispatchTimeoutSeconds));
            }
            var token = rowCts?.Token ?? ct;

            try
            {
                // 抢占前先判定本进程是否有消费者：无则整行跳过（不抢占、不计失败），留给其他实例
                var eventType = DomainEventOutboxSerializer.ResolveType(row.EventType);
                if (eventType is not null && !HasConsumers(eventType))
                {
                    Log.LogInformation5(logger, row.EventName, row.Id);
                    continue;
                }

                if (await TryClaimAsync(row.Id, token))
                {
                    await DispatchRowAsync(row.Id, token);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 本行超时（非宿主停止）：该行未抢占成功或已按失败处理，继续下一行
                Log.LogWarning2(logger, row.Id);
            }
        }

        if (rows.Count > 0)
        {
            Log.LogInformation3(logger, rows.Count, pending);
        }
    }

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
            Log.LogInformation4(logger, published, dead, inbox);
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

    /// <summary>条件 UPDATE 抢占：仅当行仍待派发、已到期且无人持锁时成功（返回 1）</summary>
    private async Task<bool> TryClaimAsync(long id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // 租约至少比逐行派发超时多 30s：避免消费者还在执行时租约先到期被其他实例接管
        var leaseSeconds = Math.Max(Math.Max(1, _options.LeaseSeconds),
            Math.Max(0, _options.RowDispatchTimeoutSeconds) + 30);
        var affected = await fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.LockOwner, _owner)
            .Set(a => a.LockedUntilUnixMs, now + leaseSeconds * 1000L)
            .Where(a => a.Id == id
                        && a.Status == DomainEventOutboxEntry.Pending
                        && (a.NextAttemptAtUnixMs == null || a.NextAttemptAtUnixMs <= now)
                        && (a.LockedUntilUnixMs == null || a.LockedUntilUnixMs < now))
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    private async Task DispatchRowAsync(long id, CancellationToken ct)
    {
        var row = await fsql.Select<DomainEventOutboxEntry>().Where(a => a.Id == id).FirstAsync(ct);
        if (row is null)
        {
            return;
        }

        IDomainEvent domainEvent;
        try
        {
            domainEvent = DomainEventOutboxSerializer.Deserialize(row.EventType, row.Payload);
        }
        catch (Exception ex)
        {
            // 类型缺失/坏 JSON：重试无法恢复，直接死信（docs/需求说明-01-系统基础设施.md Outbox §8.2）
            Log.LogError5(logger, ex, row.EventName, id);
            await MarkDeadAsync(row, ex, CancellationToken.None);
            return;
        }

        try
        {
            // 立即派发路径只有 id：反序列化后、发布前再判定一次（与中继同语义）
            if (!HasConsumers(domainEvent.GetType()))
            {
                Log.LogInformation5(logger, row.EventName, id);
                await ReleaseAsync(id, CancellationToken.None);
                return;
            }

            // 安装消息环境值：幂等发布器据此登记收件箱（Inbox）
            using (OutboxMessageContext.BeginScope(id))
            {
                await publisher.Publish(domainEvent, ct);
                // 跨进程投递排在进程内分发之后：失败则整行按失败退避重试，
                // 重试会重新派发进程内消费者（由 Inbox 以 message_id 幂等去重），故不会重复产生副作用。
                await PublishIntegrationAsync(id, domainEvent, row, ct);
                // 观察通知必须先完成持久化入队；失败由本行退避重试，已入队投递按 outbox_id + trigger_id 幂等
                await PublishObservedAsync(id, row, ct);
            }
            // 状态回写不受请求取消/派发超时影响：已投递事实必须落库，否则租约到期会重复投递
            await MarkPublishedAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxFailed();
            Log.LogError6(logger, ex, row.EventName, id);
            try
            {
                await MarkFailedAsync(row, ex, CancellationToken.None);
            }
            catch (Exception markEx)
            {
                // 标记失败时租约到期后中继会再次尝试，不向外抛出
                Log.LogError2(logger, markEx, row.EventName, id);
            }
        }
    }

    /// <summary>
    /// 跨进程投递：仅对实现了 <see cref="IIntegrationEvent"/> 且已注册传输层的事件生效。
    /// 异常一律向上抛出——由外层按失败退避重试，避免"进程内已消费、跨进程静默丢失"的不一致。
    /// </summary>
    private async Task PublishIntegrationAsync(long id, IDomainEvent domainEvent, DomainEventOutboxEntry row,
        CancellationToken ct)
    {
        if (integrationTransport is null || domainEvent is not IIntegrationEvent integrationEvent)
        {
            return;
        }

        await integrationTransport.PublishAsync(
            new IntegrationEventEnvelope(id, integrationEvent.EventName, row.EventType, row.Payload, row.OccurredAt),
            ct);
    }

    /// <summary>
    /// 观察通知：把已派发的领域事件广播给持久化观察者。
    /// 入队异常向上抛出，由外层退避重试，避免事件已标记完成但触发器投递永久丢失。
    /// </summary>
    private async Task PublishObservedAsync(long id, DomainEventOutboxEntry row, CancellationToken ct)
    {
        // 观察者不在本进程时不得发布：Mediator 对零 Handler 直接短路，发了也不会有人入队
        if (!HasConsumers(typeof(DomainEventObserved)))
        {
            return;
        }

        await publisher.Publish(
            new DomainEventObserved(id, row.EventName, row.EventType, row.Payload, row.OccurredAt), ct);
    }

    /// <summary>释放租约但保持 Pending：把「本进程无消费者」与「派发失败」区分开（不动 RetryCount / NextAttemptAt）。</summary>
    private async Task ReleaseAsync(long id, CancellationToken ct)
    {
        await fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockedUntilUnixMs, (long?)null)
            .Where(a => a.Id == id && a.LockOwner == _owner)
            .ExecuteAffrowsAsync(ct);
    }

    private async Task MarkPublishedAsync(long id, CancellationToken ct)
    {
        var affected = await fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.Status, DomainEventOutboxEntry.Published)
            .Set(a => a.PublishedAt, DateTime.UtcNow)
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockedUntilUnixMs, (long?)null)
            .Where(a => a.Id == id && a.LockOwner == _owner)
            .ExecuteAffrowsAsync(ct);

        if (affected == 1)
        {
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxPublished();
            return;
        }

        // 租约已过期且被其他实例接管：本次投递可能重复，交由消费者幂等兜底
        Log.LogWarning7(logger, id);
    }

    private async Task MarkDeadAsync(DomainEventOutboxEntry row, Exception exception, CancellationToken ct)
    {
        var affected = await fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.Status, DomainEventOutboxEntry.Dead)
            .Set(a => a.RetryCount, row.RetryCount + 1)
            .Set(a => a.LastError, Truncate(exception.Message, 2000))
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockedUntilUnixMs, (long?)null)
            .Where(a => a.Id == row.Id && a.LockOwner == _owner)
            .ExecuteAffrowsAsync(ct);

        if (affected == 1)
        {
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxDead();
            return;
        }
        Log.LogWarning8(logger, row.EventName, row.Id);
    }

    private async Task MarkFailedAsync(DomainEventOutboxEntry row, Exception exception, CancellationToken ct)
    {
        var retry = row.RetryCount + 1;
        var isDead = retry >= Math.Max(1, _options.MaxRetryCount);
        var update = fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.RetryCount, retry)
            .Set(a => a.LastError, Truncate(exception.Message, 2000))
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockedUntilUnixMs, (long?)null)
            .Where(a => a.Id == row.Id && a.LockOwner == _owner);

        if (isDead)
        {
            update = update.Set(a => a.Status, DomainEventOutboxEntry.Dead);
        }
        else
        {
            update = update.Set(a => a.NextAttemptAtUnixMs,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + BackoffMs(retry));
        }

        var affected = await update.ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            Log.LogWarning9(logger, row.EventName, row.Id);
            return;
        }
        if (isDead)
        {
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxDead();
        }
    }

    /// <summary>指数退避：initial * 2^(retry-1)，封顶 maxRetryDelay（返回毫秒）</summary>
    private long BackoffMs(int retry)
    {
        var seconds = _options.InitialRetryDelaySeconds * Math.Pow(2, Math.Max(0, retry - 1));
        return (long)Math.Round(Math.Min(seconds, _options.MaxRetryDelaySeconds) * 1000);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "发件箱立即派发失败（保留待中继重试）")]
        public static partial void LogError1(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "发件箱行派发超时，等待下一轮重试 #{Id}")]
        public static partial void LogWarning2(ILogger logger, long id);

        [LoggerMessage(Level = LogLevel.Information, Message = "发件箱中继本轮扫描 {Scanned} 条待派发事件（积压 {Pending} 条）")]
        public static partial void LogInformation3(ILogger logger, int scanned, long pending);

        [LoggerMessage(Level = LogLevel.Information, Message = "发件箱清理完成：已发布 {Published} 条、死信 {Dead} 条、收件箱 {Inbox} 条")]
        public static partial void LogInformation4(ILogger logger, int published, int dead, int inbox);

        [LoggerMessage(Level = LogLevel.Information, Message = "发件箱行跳过（本进程无消费者，留待其他实例）：{EventName} #{Id}")]
        public static partial void LogInformation5(ILogger logger, string eventName, long id);

        [LoggerMessage(Level = LogLevel.Error, Message = "领域事件反序列化失败，置为死信：{EventName} #{Id}")]
        public static partial void LogError5(ILogger logger, Exception exception, string eventName, long id);

        [LoggerMessage(Level = LogLevel.Error, Message = "领域事件派发失败（保留待重试）：{EventName} #{Id}")]
        public static partial void LogError6(ILogger logger, Exception exception, string eventName, long id);

        [LoggerMessage(Level = LogLevel.Warning, Message = "发件箱已投递但状态更新未命中（租约过期或已被接管，存在重复投递风险）：#{Id}")]
        public static partial void LogWarning7(ILogger logger, long id);

        [LoggerMessage(Level = LogLevel.Warning, Message = "发件箱死信状态更新未命中（租约过期或已被接管）：{EventName} #{Id}")]
        public static partial void LogWarning8(ILogger logger, string eventName, long id);

        [LoggerMessage(Level = LogLevel.Warning, Message = "发件箱失败状态更新未命中（租约过期或已被接管）：{EventName} #{Id}")]
        public static partial void LogWarning9(ILogger logger, string eventName, long id);

        [LoggerMessage(Level = LogLevel.Error, Message = "更新发件箱失败状态时出错：{EventName} #{Id}")]
        public static partial void LogError2(ILogger logger, Exception exception, string? eventName, long id);

}
}
