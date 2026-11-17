namespace RuoYi.Domain.Common;

/// <summary>
/// 领域事件标记接口（对应源 Spring Event / ruoyi-api 事件）。
/// 落地：Mediator INotification 承载（OperLogEvent/LoginInfoEvent/ProcessEvent…）。
/// </summary>
public interface IDomainEvent;

/// <summary>
/// 仓储接口（领域层定义，基础设施层以 FreeSql 实现；IQueryable 与 ORM 解耦）。
/// </summary>
public interface IRepository<TEntity> where TEntity : class
{
    Task<TEntity?> GetByIdAsync(long id, CancellationToken ct = default);

    Task<IReadOnlyList<TEntity>> GetAllAsync(CancellationToken ct = default);
}

/// <summary>
/// 工作单元（跨聚合/跨服务一致性：业务写入 + CAP Outbox 同库同事务，见 docs §3.2）
/// </summary>
public interface IUnitOfWork : IDisposable, IAsyncDisposable
{
    Task BeginAsync(CancellationToken ct = default);

    Task CommitAsync(CancellationToken ct = default);

    Task RollbackAsync(CancellationToken ct = default);
}