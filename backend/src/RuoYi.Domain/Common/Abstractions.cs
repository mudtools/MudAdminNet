namespace RuoYi.Domain.Common;

/// <summary>
/// 工作单元（用例级事务边界）：
/// 由 Application 的 TransactionPipelineBehavior 包裹 Command，业务写入与后续 CAP Outbox 同库同事务，
/// 实现见 Infrastructure.Persistence.UnitOfWork（显式事务传递，不依赖线程本地状态）。
/// </summary>
public interface IUnitOfWork
{
    /// <summary>开启事务（同一作用域内重复调用为空操作）</summary>
    Task BeginAsync(CancellationToken ct = default);

    /// <summary>提交事务</summary>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>回滚事务（未开启时忽略）</summary>
    Task RollbackAsync(CancellationToken ct = default);
}
