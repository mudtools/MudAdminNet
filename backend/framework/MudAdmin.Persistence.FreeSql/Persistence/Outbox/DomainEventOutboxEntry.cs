namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 领域事件发件箱（docs/需求说明-01-系统基础设施.md Outbox 章）：
/// 根事务提交前与业务数据同事务写入，提交后立即派发；失败保留待中继重试。
/// 普通类而非聚合实体：不参与领域事件登记，也不带审计列（入队时间即 CreatedAt）。
/// </summary>
public sealed class DomainEventOutboxEntry
{
    /// <summary>待派发</summary>
    public const int Pending = 0;

    /// <summary>已派发</summary>
    public const int Published = 1;

    /// <summary>死信（重试超限或消息不可反序列化）</summary>
    public const int Dead = 2;

    /// <summary>雪花主键</summary>
    public long Id { get; set; }

    /// <summary>事件稳定逻辑键（{Context}.{EventName}.v{SchemaVersion}，唯一落库与反序列化键）</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>事件模式版本（由稳定键末段解析，默认 1）</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>事件 JSON</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>事件发生时间（UTC）</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>入队时间（UTC）</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>状态：0 待派发 / 1 已派发 / 2 死信</summary>
    public int Status { get; set; }

    /// <summary>已失败次数</summary>
    public int RetryCount { get; set; }

    /// <summary>下次可尝试时间（Unix 毫秒；数值比较避免各驱动 DateTime 精度/时区差异）</summary>
    public long? NextAttemptAtUnixMs { get; set; }

    /// <summary>最近一次错误</summary>
    public string? LastError { get; set; }

    /// <summary>成功派发时间（UTC）</summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>租约到期时间（Unix 毫秒；多实例抢占）</summary>
    public long? LockedUntilUnixMs { get; set; }

    /// <summary>租约持有者（进程号 + GUID）</summary>
    public string? LockOwner { get; set; }
}
