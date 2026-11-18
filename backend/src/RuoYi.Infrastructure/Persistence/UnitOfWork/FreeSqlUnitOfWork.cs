using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现：事务委托给 Scoped 的 <see cref="DbSession"/>（显式事务传递，异步安全），
/// 并在提交成功后派发已登记聚合的领域事件。
/// 事件派发为"提交后尽力而为"：失败只记录日志，不改变已提交的业务结果（Outbox 接入前的已知取舍）。
/// </summary>
public sealed class FreeSqlUnitOfWork(
    IFreeSql fsql,
    DbSession session,
    IPublisher publisher,
    ILogger<FreeSqlUnitOfWork> logger) : IUnitOfWork
{
    private readonly List<IAggregateRoot> _tracked = [];

    public Task BeginAsync(CancellationToken ct = default)
    {
        session.Begin(fsql);
        return Task.CompletedTask;
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        session.Commit();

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
        session.Rollback();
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
}
