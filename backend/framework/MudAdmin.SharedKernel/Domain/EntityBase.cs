namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 实体基类：承载领域事件收集能力（聚合根与普通实体均可 raise）。
/// 审计字段等持久化关注点仍留在 <see cref="AuditableEntity"/>，两者职责分离。
/// </summary>
public abstract class EntityBase : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>待派发的领域事件</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>登记领域事件（由聚合行为方法内部调用）</summary>
    protected void RaiseDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    /// <summary>清空事件（工作单元提交成功/回滚后调用）</summary>
    public void ClearDomainEvents() => _domainEvents.Clear();
}
