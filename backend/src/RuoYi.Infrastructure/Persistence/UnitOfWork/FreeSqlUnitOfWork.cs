using Microsoft.Extensions.Logging;

using RuoYi.Infrastructure.Persistence.Outbox;

using FreeSqlUow = FreeSql.IUnitOfWork;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现（transaction-refactor-plan §3.4 + aggregate-event-registry-plan §3）：
/// 事务委托给 Scoped <see cref="UnitOfWorkManager"/>，业务代码经默认 Scoped IFreeSql（uowm.Orm 代理）
/// 自动加入当前事务，零事务构造注入。
/// 深度计数支持嵌套 ITransactionalCommand：仅根提交真正 Commit，内层提交为语义空操作。
/// 领域事件登记经 <see cref="AggregateEventRegistry"/> 环境槽：根 Begin 安装；
/// 根提交前取事件写入发件箱（与业务同事务），提交后立即派发并标记，失败保留 pending 由中继重试。
/// </summary>
public sealed class FreeSqlUnitOfWork(
    UnitOfWorkManager uowManager,
    AggregateEventRegistry registry,
    DomainEventOutboxWriter outbox,
    DomainEventOutboxDispatcher dispatcher,
    ILogger<FreeSqlUnitOfWork> logger) : IUnitOfWork, IDisposable
{
    private FreeSqlUow? _rootUow;
    private AggregateEventRegistry? _previousAmbient;
    private bool _ambientInstalled;
    private int _depth;

    public int Depth => _depth;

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

        // 先取事件并在提交前写入发件箱：Outbox 行与业务数据同事务提交/回滚（Outbox 原子性）
        var events = registry.TakeDomainEvents();
        long[] outboxIds = [];
        try
        {
            outboxIds = outbox.Enqueue(events);
            uow.Commit();
        }
        catch
        {
            // 入队或提交失败：兜底回滚（UnitOfWorkManager.Dispose 会自动提交未提交事务，必须先滚）
            try
            {
                uow.Rollback();
            }
            catch (Exception rollbackEx)
            {
                logger.LogError(rollbackEx, "根事务提交失败后的回滚出错");
            }
            throw;
        }
        finally
        {
            uow.Dispose();
            // 必须先卸载环境再派发：提交后的消费者写库不得被登记（aggregate-event-registry-plan §3.2）
            RestoreAmbient();
        }

        // 派发发生在业务提交之后：不得沿用请求 token，否则客户端断开会把正常投递误判为失败并留下过期租约
        return outboxIds.Length == 0 ? Task.CompletedTask : dispatcher.DispatchAsync(outboxIds, CancellationToken.None);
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
