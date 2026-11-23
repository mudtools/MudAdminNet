using MudAdmin.Infrastructure.Abstractions.Persistence;

using MudAdmin.Persistence.FreeSql.Persistence.Inbox;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 消费者收件箱映射（Inbox）：复合主键 (message_id, handler_name)，
/// processed_at 仅展示与清理用；表结构由本映射经 CodeFirst 自动同步创建。
/// </summary>
public sealed class InboxEntityMappings : EntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        Map<EventInboxEntry>(fsql, "sys_event_inbox", [], a =>
        {
            a.Property(p => p.MessageId).Name("message_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.HandlerName).Name("handler_name").IsPrimary(true).IsNullable(false).StringLength(300).Position(2);
            a.Property(p => p.ProcessedAt).Name("processed_at").IsNullable(false).Position(3);
        });
    }
}
