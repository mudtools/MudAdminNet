using Microsoft.Extensions.Logging;

using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Exceptions;

using FreeSqlUow = FreeSql.IUnitOfWork;

namespace MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现（transaction-refactor-plan §3.4 + aggregate-event-registry-plan §3）：
/// 事务委托给 Scoped <see cref="UnitOfWorkManager"/>，业务代码经默认 Scoped IFreeSql（uowm.Orm 代理）
/// 自动加入当前事务，零事务构造注入。
/// 深度计数支持嵌套 ITransactionalCommand：仅根提交真正 Commit，内层提交为语义空操作。
/// 领域事件登记经 <see cref="AggregateEventRegistry"/> 环境槽：根 Begin 安装；
/// 根提交前取事件写入发件箱（与业务同事务），提交后立即派发并标记，失败保留 pending 由中继重试。
/// </summary>
public sealed partial class FreeSqlUnitOfWork(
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

    public bool IsActive => _depth > 0 && _rootUow?.GetOrBeginTransaction(false) is not null;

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
        catch (Exception ex) when (IsUniqueConstraintViolation(ex))
        {
            // W5/B6：并发漏过应用层先查后插时，唯一索引兜底拦截——转友好业务错误
            RollbackAfterCommitFailure(uow);
            throw new ServiceException("数据已存在，请勿重复提交");
        }
        catch
        {
            // 入队或提交失败：兜底回滚（UnitOfWorkManager.Dispose 会自动提交未提交事务，必须先滚）
            RollbackAfterCommitFailure(uow);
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

    /// <summary>唯一索引冲突识别（MySQL "Duplicate entry" / SQLite "UNIQUE constraint failed"，沿异常链查找）</summary>
    private static bool IsUniqueConstraintViolation(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)
                || e.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void RollbackAfterCommitFailure(FreeSqlUow uow)
    {
        try
        {
            uow.Rollback();
        }
        catch (Exception rollbackEx)
        {
            Log.LogError1(logger, rollbackEx);
        }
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

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "根事务提交失败后的回滚出错")]
        public static partial void LogError1(ILogger logger, Exception exception);

    }
}
