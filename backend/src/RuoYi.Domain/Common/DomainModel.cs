using Mediator;

namespace RuoYi.Domain.Common;

/// <summary>
/// 领域事件标记（对应 DDD 的 Domain Event）。
/// 直接实现 Mediator 的 <see cref="INotification"/>：Domain 只依赖纯抽象包，
/// 聚合 raise 后无需适配器即可被事务提交后的分发器投递。
/// </summary>
public interface IDomainEvent : INotification
{
    /// <summary>发生时间（UTC）</summary>
    DateTime OccurredOn { get; }
}

/// <summary>领域事件基类：统一携带发生时间</summary>
public abstract record DomainEvent : IDomainEvent
{
    public DateTime OccurredOn { get; } = DateTime.UtcNow;
}

/// <summary>可收集领域事件的实体契约</summary>
public interface IHasDomainEvents
{
    /// <summary>待派发的领域事件（提交后由工作单元清空）</summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    /// <summary>清空事件（提交成功或回滚后调用）</summary>
    void ClearDomainEvents();
}

/// <summary>
/// 聚合根标记：仓储端口、工作单元追踪、一致性边界的识别点。
/// 实现方必须同时继承 <see cref="EntityBase"/>（提供事件收集能力）。
/// </summary>
public interface IAggregateRoot : IHasDomainEvents;

/// <summary>
/// 值对象基类（不可变、按值相等）。
/// 当前骨架尚未有承载真实不变量的值（工作流节点/金额等在后续模块引入），
/// 这里先提供基类与相等性实现，避免为演示而制造无意义的值对象。
/// </summary>
public abstract class ValueObject
{
    protected abstract IEnumerable<object?> GetEqualityComponents();

    public override bool Equals(object? obj)
        => obj is ValueObject other
           && GetType() == other.GetType()
           && GetEqualityComponents().SequenceEqual(other.GetEqualityComponents());

    public override int GetHashCode()
        => GetEqualityComponents()
            .Aggregate(17, (hash, component) => (hash * 31) + (component?.GetHashCode() ?? 0));

    public static bool operator ==(ValueObject? left, ValueObject? right)
        => left?.Equals(right) ?? right is null;

    public static bool operator !=(ValueObject? left, ValueObject? right) => !(left == right);
}
