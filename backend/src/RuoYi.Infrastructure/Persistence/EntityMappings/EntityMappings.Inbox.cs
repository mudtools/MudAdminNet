using RuoYi.Infrastructure.Persistence.Inbox;

namespace RuoYi.Infrastructure.Persistence.EntityMappings;

/// <summary>
/// 消费者收件箱映射（Inbox）：复合主键 (message_id, handler_name)，
/// processed_at 仅展示与清理用。DDL 见 db/outbox/sys_event_inbox_mysql.sql。
/// </summary>
public static partial class EntityMappings
{
    private static void ConfigureInbox(IFreeSql fsql)
    {
        Map<EventInboxEntry>(fsql, "sys_event_inbox", [], a =>
        {
            a.Property(p => p.MessageId).Name("message_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.HandlerName).Name("handler_name").IsPrimary(true).IsNullable(false).StringLength(300).Position(2);
            a.Property(p => p.ProcessedAt).Name("processed_at").IsNullable(false).Position(3);
        });
    }
}
