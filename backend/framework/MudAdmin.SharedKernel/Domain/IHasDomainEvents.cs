namespace MudAdmin.SharedKernel.Domain;

/// <summary>可收集领域事件的实体契约</summary>
public interface IHasDomainEvents
{
    /// <summary>待派发的领域事件（提交后由工作单元清空）</summary>
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    /// <summary>清空事件（提交成功或回滚后调用）</summary>
    void ClearDomainEvents();
}
