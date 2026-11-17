using RuoYi.Domain.Common;

namespace RuoYi.Application.Common.Ports;

/// <summary>
/// 工作单元（用例级事务边界）：
/// 由 <see cref="Behaviors.TransactionPipelineBehavior{TRequest,TResponse}"/> 包裹标记为事务性的 Command；
/// 聚合通过 <see cref="Track"/> 登记，提交成功后由实现派发其领域事件。
/// 端口定义在应用层（与仓储端口一致），实现见 Infrastructure.Persistence.UnitOfWork。
/// </summary>
public interface IUnitOfWork
{
    /// <summary>开启事务（同一作用域内重复调用为空操作）</summary>
    Task BeginAsync(CancellationToken ct = default);

    /// <summary>提交事务；成功后派发已登记聚合的领域事件（失败仅记录日志，不回滚已提交数据）</summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>回滚事务并丢弃未提交的领域事件</summary>
    Task RollbackAsync(CancellationToken ct = default);

    /// <summary>登记聚合（仓储在保存成功后调用），其领域事件将在提交后派发</summary>
    void Track(IAggregateRoot aggregate);
}
