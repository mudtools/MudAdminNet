using Microsoft.Extensions.Logging;

using FreeSqlUow = FreeSql.IUnitOfWork;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现（transaction-refactor-plan §3.4 + aggregate-event-registry-plan §3）：
/// 事务委托给 Scoped <see cref="UnitOfWorkManager"/>，业务代码经默认 Scoped IFreeSql（uowm.Orm 代理）
/// 自动加入当前事务，零事务构造注入。
/// 深度计数支持嵌套 ITransactionalCommand：仅根提交真正 Commit，内层提交为语义空操作。
/// 领域事件登记经 <see cref="AggregateEventRegistry"/> 环境槽：根 Begin 安装、根提交先卸载再派发；
/// 派发为"提交后尽力而为"：失败只记录日志，不改变已提交的业务结果（Outbox 接入前的已知取舍）。
/// </summary>
public sealed class FreeSqlUnitOfWork(
    UnitOfWorkManager uowManager,
    AggregateEventRegistry registry,
    IPublisher publisher,
    ILogger<FreeSqlUnitOfWork> logger) : IUnitOfWork, IDisposable
{
    private FreeSqlUow? _rootUow;
    private AggregateEventRegistry? _previousAmbient;
    private bool _ambientInstalled;
    private int _depth;

    public Task BeginAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            _previousAmbient = AggregateEventRegistry.Install(registry);
            _ambientInstalled = true;
            try
            {
                _rootUow = uowManager.Begin(Propagation.Required);
            }
            catch
            {
                RestoreAmbient();
                throw;
            }
        }
        _depth++;
        return Task.CompletedTask;
    }

    // 注意：本方法必须保持非 async——AsyncLocal 的写入在 async 方法返回时会被 ExecutionContext
    // 还原，导致环境卸载对调用方不可见（aggregate-event-registry-plan §3.2）。
    public Task CommitAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            return Task.CompletedTask;
        }
        if (--_depth > 0)
        {
            return Task.CompletedTask;
        }

        var uow = _rootUow;
        _rootUow = null;
        if (uow is null)
        {
            RestoreAmbient();
            return Task.CompletedTask;
        }
        try
        {
            uow.Commit();
        }
        finally
        {
            uow.Dispose();
            // 必须先卸载环境再派发：提交后的消费者写库不得被登记（aggregate-event-registry-plan §3.2）
            RestoreAmbient();
        }

        var events = registry.TakeDomainEvents();
        return events.Count == 0 ? Task.CompletedTask : PublishAsync(events, ct);
    }

    public Task RollbackAsync(CancellationToken ct = default)
    {
        _depth = 0;
        RollbackCore();
        RestoreAmbient();
        registry.Discard();
        return Task.CompletedTask;
    }

    public void Track(IAggregateRoot aggregate) => registry.Track(aggregate);

    // UnitOfWorkManager.Dispose 会自动提交未提交事务：作用域结束前必须先回滚兜底。
    // DI 释放顺序由构造依赖保证（本服务先于 UnitOfWorkManager 释放）。
    public void Dispose()
    {
        _depth = 0;
        RollbackCore();
        RestoreAmbient();
        registry.Discard();
    }

    private async Task PublishAsync(IReadOnlyList<IDomainEvent> events, CancellationToken ct)
    {
        foreach (var domainEvent in events)
        {
            try
            {
                await publisher.Publish(domainEvent, ct);
                AggregateEventMetrics.OnDispatched();
            }
            catch (Exception ex)
            {
                AggregateEventMetrics.OnDispatchFailed();
                logger.LogError(ex, "领域事件派发失败（事务已提交）：{EventType}", domainEvent.GetType().Name);
            }
        }
    }

    private void RestoreAmbient()
    {
        if (!_ambientInstalled)
        {
            return;
        }
        AggregateEventRegistry.Restore(_previousAmbient);
        _previousAmbient = null;
        _ambientInstalled = false;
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
