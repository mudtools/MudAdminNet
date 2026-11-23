namespace MudAdmin.Persistence.FreeSql.Persistence.Inbox;

/// <summary>
/// 标记 Handler 跳过 Inbox 去重：适用于纯日志、只读或自带幂等键的外部 I/O 处理器。
/// 被标记的 Handler 不会开启幂等事务，也不会写入 sys_event_inbox；重复投递会重复执行。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SkipInboxAttribute : Attribute
{
}
