using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Contracts.Persistence;

/// <summary>
/// 工作单元（用例级事务边界）：
/// 由应用层 TransactionPipelineBehavior 包裹默认事务的 Command（显式 <c>INonTransactionalCommand</c> 退出）；
/// 聚合通过 <see cref="Track"/> 登记，提交成功后由实现派发其领域事件。
/// 跨模块端口，实现见 Infrastructure.Persistence.UnitOfWork。
/// </summary>
public interface IUnitOfWork
{
    /// <summary>当前嵌套深度；0 表示不在事务中（用于区分"是否由当前调用开启根事务"）</summary>
    int Depth { get; }

    /// <summary>
    /// 根事务是否已被内层回滚标记为仅回滚：为真时 SQL 仍落在同一根事务内，
    /// 但根终结只会物理回滚，提交必抛 <see cref="MudAdmin.SharedKernel.Exceptions.TransactionAbortedException"/>。
    /// </summary>
    bool IsRollbackOnly { get; }

    /// <summary>当前工作单元是否已开启真实数据库事务；用于行锁前校验，不以 ORM 代理环境槽推断。</summary>
    bool IsActive { get; }

    /// <summary>开启事务（深度计数 Required：嵌套调用仅加深计数，只有根提交真正落地）</summary>
    Task BeginAsync(CancellationToken ct = default);

    /// <summary>提交事务；成功后派发已登记聚合的领域事件（失败仅记录日志，不回滚已提交数据）</summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>
    /// 回滚事务并丢弃未提交的领域事件。回滚是尽力而为：实现不得因连接已断开等回滚失败
    /// 向调用方抛出异常（否则会覆盖触发回滚的原始业务异常）。
    /// </summary>
    Task RollbackAsync(CancellationToken ct = default);

    /// <summary>登记聚合（仓储在保存成功后调用），其领域事件将在提交后派发</summary>
    void Track(IAggregateRoot aggregate);
}