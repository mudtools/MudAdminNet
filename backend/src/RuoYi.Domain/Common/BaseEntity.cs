namespace RuoYi.Domain.Common;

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

/// <summary>
/// 审计基类（对应源 BaseEntity 的 create_dept/create_by/create_time/update_by/update_time）。
/// 自动填充由 FreeSql Aop.CurdBefore 统一注入（Persistence/AuditAop），不在此处赋值。
/// </summary>
public abstract class AuditableEntity : EntityBase
{
    /// <summary>创建部门</summary>
    public long? CreateDept { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新者</summary>
    public long? UpdateBy { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>
/// 逻辑删除实体基类（del_flag：0 存在 / 1 删除；FreeSql 全局过滤器统一挂载）
/// </summary>
public abstract class LogicalDeleteEntity : AuditableEntity
{
    /// <summary>删除标志（0代表存在 1代表删除）</summary>
    public string? DelFlag { get; set; } = "0";
}
