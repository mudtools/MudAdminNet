namespace RuoYi.SharedKernel.Domain;

/// <summary>领域事件基类：统一携带发生时间</summary>
public abstract record DomainEvent : IDomainEvent
{
    /// <summary>发生时间（UTC）</summary>
    public DateTime OccurredOn { get; } = DateTime.UtcNow;
}
