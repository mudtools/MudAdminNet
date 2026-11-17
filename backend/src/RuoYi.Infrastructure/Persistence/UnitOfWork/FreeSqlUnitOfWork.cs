using FreeSql;
using RuoYi.Domain.Common;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元实现：把事务开启/提交/回滚委托给 Scoped 的 <see cref="DbSession"/>，
/// 仓储通过会话拿到显式事务（见 DbSession 注释）。
/// </summary>
public sealed class FreeSqlUnitOfWork(IFreeSql fsql, DbSession session) : IUnitOfWork
{
    public Task BeginAsync(CancellationToken ct = default)
    {
        session.Begin(fsql);
        return Task.CompletedTask;
    }

    public Task CommitAsync(CancellationToken ct = default)
    {
        session.Commit();
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken ct = default)
    {
        session.Rollback();
        return Task.CompletedTask;
    }
}
