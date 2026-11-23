using MudAdmin.Infrastructure.Abstractions.Persistence;

using MudAdmin.Persistence.FreeSql.Persistence.Outbox;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 领域事件发件箱映射（Outbox）：表/列/索引由本映射经 CodeFirst 自动同步创建。
/// 主键为应用侧雪花 ID；状态/重试计数为整型，便于条件更新与索引过滤。
/// </summary>
public sealed class OutboxEntityMappings : EntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        Map<DomainEventOutboxEntry>(fsql, "domain_event_outbox", [], a =>
        {
            a.Property(p => p.Id).Name("outbox_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.EventType).Name("event_type").IsNullable(false).StringLength(500).Position(2);
            a.Property(p => p.EventName).Name("event_name").IsNullable(false).StringLength(200).Position(3);
            a.Property(p => p.Payload).Name("payload").IsNullable(false).StringLength(-1).Position(4);
            a.Property(p => p.OccurredAt).Name("occurred_at").IsNullable(false).Position(5);
            a.Property(p => p.CreatedAt).Name("created_at").IsNullable(false).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(false).Position(7);
            a.Property(p => p.RetryCount).Name("retry_count").IsNullable(false).Position(8);
            a.Property(p => p.NextAttemptAtUnixMs).Name("next_attempt_at").IsNullable(true).Position(9);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(2000).Position(10);
            a.Property(p => p.PublishedAt).Name("published_at").IsNullable(true).Position(11);
            a.Property(p => p.LockedUntilUnixMs).Name("locked_until").IsNullable(true).Position(12);
            a.Property(p => p.LockOwner).Name("lock_owner").IsNullable(true).StringLength(64).Position(13);

            // 分别建状态/到期/租约索引，覆盖中继查询条件
            a.Index("idx_domain_event_outbox_status", "status");
            a.Index("idx_domain_event_outbox_next_attempt", "next_attempt_at");
            a.Index("idx_domain_event_outbox_locked", "locked_until");
        });
    }
}
