using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Domain;

using FreeSqlUow = FreeSql.IUnitOfWork;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现（transaction-refactor-plan §3.4）：事务委托给 Scoped <see cref="UnitOfWorkManager"/>，
/// 业务代码经默认 Scoped IFreeSql（uowm.Orm 代理）自动加入当前事务，零事务构造注入。
/// 深度计数支持嵌套 ITransactionalCommand：仅根提交真正 Commit，内层提交为语义空操作。
/// 提交成功后派发已登记聚合的领域事件；派发为"提交后尽力而为"：失败只记录日志，
/// 不改变已提交的业务结果（Outbox 接入前的已知取舍）。
/// </summary>
public sealed class FreeSqlUnitOfWork(
    UnitOfWorkManager uowManager,
    IPublisher publisher,
    ILogger<FreeSqlUnitOfWork> logger) : IUnitOfWork, IDisposable
{
    private readonly List<IAggregateRoot> _tracked = [];
    private FreeSqlUow? _rootUow;
    private int _depth;

    public Task BeginAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            _rootUow = uowManager.Begin(Propagation.Required);
        }
        _depth++;
        return Task.CompletedTask;
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            return;
        }
        if (--_depth > 0)
        {
            return;
        }

        var uow = _rootUow;
        _rootUow = null;
        if (uow is null)
        {
            return;
        }
        try
        {
            uow.Commit();
        }
        finally
        {
            uow.Dispose();
        }

        var events = _tracked.SelectMany(aggregate => aggregate.DomainEvents).ToArray();
        foreach (var aggregate in _tracked)
        {
            aggregate.ClearDomainEvents();
        }
        _tracked.Clear();

        foreach (var domainEvent in events)
        {
            try
            {
                await publisher.Publish(domainEvent, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "领域事件派发失败（事务已提交）：{EventType}", domainEvent.GetType().Name);
            }
        }
    }

    public Task RollbackAsync(CancellationToken ct = default)
    {
        _depth = 0;
        RollbackCore();
        foreach (var aggregate in _tracked)
        {
            aggregate.ClearDomainEvents();
        }
        _tracked.Clear();
        return Task.CompletedTask;
    }

    public void Track(IAggregateRoot aggregate)
    {
        if (!_tracked.Contains(aggregate))
        {
            _tracked.Add(aggregate);
        }
    }

    // UnitOfWorkManager.Dispose 会自动提交未提交事务：作用域结束前必须先回滚兜底。
    // DI 释放顺序由构造依赖保证（本服务先于 UnitOfWorkManager 释放）。
    public void Dispose()
    {
        _depth = 0;
        RollbackCore();
        _tracked.Clear();
    }

    private void RollbackCore()
    {
        var uow = _rootUow;
        _rootUow = null;
        if (uow is null)
        {
            return;
        }
        try
        {
            uow.Rollback();
        }
        finally
        {
            uow.Dispose();
        }
    }
}