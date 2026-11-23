namespace MudAdmin.SharedKernel.Domain;

/// <summary>领域事件基类：统一携带发生时间</summary>
public abstract record DomainEvent : IDomainEvent
{
    /// <summary>发生时间（UTC；init 供 Outbox 反序列化还原原始时间）</summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
