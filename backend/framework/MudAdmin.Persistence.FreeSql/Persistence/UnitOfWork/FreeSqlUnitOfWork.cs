using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Transactions;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现（docs/需求说明-01-系统基础设施.md 与 docs/adr/0002-cqrs-layering-and-transaction.md）：
/// 事务委托给 Scoped <see cref="UnitOfWorkManager"/>，业务代码经默认 Scoped IFreeSql（uowm.Orm 代理）
/// 自动加入当前事务，零事务构造注入。
/// 深度计数支持命令嵌套（批量编排逐项 Send 等）：仅根提交真正 Commit，内层提交为语义空操作。
/// rollback-only：内层回滚只标记并保留根事务与环境，根终结统一物理回滚并抛
/// <see cref="TransactionAbortedException"/>（携带首次业务根因），杜绝部分提交与自动提交泄漏。
/// 同 Scope 并发占用检测：实例字段记录占用方逻辑流，AsyncLocal 区分顺序续作与兄弟并发流。
/// 领域事件登记经 <see cref="AggregateEventRegistry"/> 环境槽：根 Begin 安装；
/// 根提交前取事件写入发件箱（与业务同事务），提交后立即派发并标记，失败保留 pending 由中继重试。
/// </summary>
public sealed partial class FreeSqlUnitOfWork(
    UnitOfWorkManager uowManager,
    AggregateEventRegistry registry,
    DomainEventOutboxWriter outbox,
    OutboxDispatcher dispatcher,
    ILogger<FreeSqlUnitOfWork> logger) : MudAdmin.Api.Contracts.Persistence.IUnitOfWork, IDisposable
{
    private global::FreeSql.IUnitOfWork? _rootUow;
    private AggregateEventRegistry? _previousAmbient;
    private bool _ambientInstalled;
    private int _depth;
    private bool _rollbackOnly;
    private Exception? _rootCause;
    private Guid? _ownedBy;
    private readonly AsyncLocal<Guid?> _flow = new();

    public int Depth => _depth;

    /// <inheritdoc />
    public bool IsRollbackOnly => _rollbackOnly;

    public bool IsActive => _depth > 0 && _rootUow?.GetOrBeginTransaction(false) is not null;

    // 注意：本方法必须保持非 async——AsyncLocal 的写入在 async 方法返回时会被 ExecutionContext
    // 还原，导致环境卸载/占用登记对调用方不可见（docs/需求说明-01-系统基础设施.md）。
    public Task BeginAsync(CancellationToken ct = default)
    {
        var flow = _flow.Value ?? Guid.NewGuid();
        _flow.Value = flow;

        // 同一 Scoped 实例被另一逻辑流占用：立即拒绝，绝不产生字段竞态或静默串事务
        if (_ownedBy is not null && _ownedBy != flow)
        {
            Log.LogConcurrentUsage(logger);
            throw new ConcurrentUowUsageException();
        }

        if (_depth == 0)
        {
            _ownedBy = flow;
            _previousAmbient = AggregateEventRegistry.Install(registry);
            _ambientInstalled = true;
            try
            {
                _rootUow = uowManager.Begin(Propagation.Required);
            }
            catch
            {
                RestoreAmbient();
                _ownedBy = null;
                throw;
            }
        }
        // 已 _rollbackOnly 时允许入栈但不清标记：后续 SQL 继续落在将被回滚的同一根事务内
        _depth++;
        return Task.CompletedTask;
    }

    // 注意：本方法必须保持非 async（同上，AsyncLocal/环境语义）。
    public Task CommitAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            return Task.CompletedTask;
        }

        if (_rollbackOnly)
        {
            // 仅回滚：绝不提交。内层只让出本层；根终结先物理回滚再抛出
            var cause = _rootCause;
            if (--_depth > 0)
            {
                Log.LogRollbackOnlyCommit(logger);
                throw new TransactionAbortedException("事务已标记为仅回滚", cause);
            }

            AbortRoot();
            Log.LogRollbackOnlyCommit(logger);
            throw new TransactionAbortedException("事务已标记为仅回滚", cause);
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
            ReleaseFlow();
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
        catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
        {
            // 并发漏过应用层先查后插时，唯一索引兜底拦截——转友好业务错误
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
            // 必须先卸载环境再派发：提交后的消费者写库不得被登记
            RestoreAmbient();
            ReleaseFlow();
        }

        // 派发发生在业务提交之后：不得沿用请求 token，否则客户端断开会把正常投递误判为失败并留下过期租约
        return outboxIds.Length == 0 ? Task.CompletedTask : dispatcher.DispatchAsync(outboxIds, CancellationToken.None);
    }

    // 注意：本方法必须保持非 async（同上，AsyncLocal/环境语义）。
    public Task RollbackAsync(CancellationToken ct = default)
    {
        var failure = TransactionFailureContext.Take();

        if (_depth > 1)
        {
            // 内层回滚：只让出本层并污染根事务，保留根事务与环境至根终结统一回滚
            _depth--;
            _rollbackOnly = true;
            if (failure is not null)
            {
                _rootCause ??= failure;
            }
            return Task.CompletedTask;
        }

        _depth = 0;
        ResetRootState();
        try
        {
            RollbackCore();
        }
        finally
        {
            // 即使回滚失败也必须卸载环境、丢弃事件，避免 AsyncLocal 污染后续操作。
            RestoreAmbient();
            registry.Discard();
            ReleaseFlow();
        }
        return Task.CompletedTask;
    }

    public void Track(IAggregateRoot aggregate) => registry.Track(aggregate);

    // UnitOfWorkManager.Dispose 会自动提交未提交事务：作用域结束前必须先回滚兜底。
    // DI 释放顺序由构造依赖保证（本服务先于 UnitOfWorkManager 释放）。
    public void Dispose()
    {
        _depth = 0;
        ResetRootState();
        RollbackCore();
        RestoreAmbient();
        registry.Discard();
        ReleaseFlow();
    }

    /// <summary>根终结拒绝提交：物理回滚根事务、恢复环境、丢弃暂存事件并释放占用。</summary>
    private void AbortRoot()
    {
        _depth = 0;
        ResetRootState();
        RollbackCore();
        RestoreAmbient();
        registry.Discard();
        ReleaseFlow();
    }

    private void ResetRootState()
    {
        _rollbackOnly = false;
        _rootCause = null;
    }

    /// <summary>释放逻辑流占用：同一逻辑流的顺序续作可再次登记，其他流不受影响。</summary>
    private void ReleaseFlow() => _ownedBy = null;

    private void RollbackAfterCommitFailure(global::FreeSql.IUnitOfWork uow)
    {
        try
        {
            uow.Rollback();
        }
        catch (Exception rollbackEx)
        {
            Log.LogRollbackFailed(logger, rollbackEx);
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
        catch (Exception ex)
        {
            // 回滚失败最常见于连接已 Broken（服务端断开/命令超时）。
            // 此时无法补救，且回滚异常会覆盖调用方真正的业务异常，因此只记日志不抛出。
            Log.LogRollbackFailed(logger, ex);
        }
        finally
        {
            try
            {
                uow.Dispose();
            }
            catch (Exception ex)
            {
                Log.LogRollbackFailed(logger, ex);
            }
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "事务回滚失败（连接可能已断开），已记录并忽略回滚异常以保留原始错误")]
        public static partial void LogRollbackFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "同一 DI Scope 并发使用 UoW：Scoped 实例已被其它逻辑流占用，请为并行分支创建独立作用域")]
        public static partial void LogConcurrentUsage(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "事务已标记为仅回滚，拒绝提交并将整根回滚（不产生部分提交）")]
        public static partial void LogRollbackOnlyCommit(ILogger logger);
    }
}
