using System.Data.Common;

using FreeSql;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// 请求级数据库会话（Scoped）：持有工作单元开启的显式事务。
/// FreeSql 3.5.311 的 <c>IAdo.TransactionCurrentThread</c> 只读且基于线程本地，
/// async 续体切线程后会丢失事务，因此仓储必须通过 <see cref="Transaction"/> 显式传递
/// （AdoNetExtensions 的 IDbTransaction 重载），不依赖线程状态。
/// 同一 Scoped 作用域内的仓储共享本会话；跨作用域共享属未定义行为。
/// </summary>
public sealed class DbSession : IDisposable
{
    private IDisposable? _lease;
    private DbConnection? _connection;

    /// <summary>当前事务（未开启为 null，此时操作走默认连接）</summary>
    public DbTransaction? Transaction { get; private set; }

    /// <summary>是否处于事务中</summary>
    public bool IsActive => Transaction is not null;

    /// <summary>开启事务（重复调用为空操作）</summary>
    public void Begin(IFreeSql fsql)
    {
        if (Transaction is not null)
        {
            return;
        }

        var lease = fsql.Ado.MasterPool.Get();
        _lease = lease;
        _connection = lease.Value;
        Transaction = _connection.BeginTransaction();
    }

    /// <summary>提交</summary>
    public void Commit()
    {
        if (Transaction is null)
        {
            return;
        }

        try
        {
            Transaction.Commit();
        }
        finally
        {
            Release();
        }
    }

    /// <summary>回滚（未开启时忽略）</summary>
    public void Rollback()
    {
        if (Transaction is null)
        {
            return;
        }

        try
        {
            Transaction.Rollback();
        }
        finally
        {
            Release();
        }
    }

    private void Release()
    {
        Transaction?.Dispose();
        Transaction = null;
        _lease?.Dispose(); // 归还连接池
        _lease = null;
        _connection = null;
    }

    /// <summary>未提交即回滚，确保连接归还</summary>
    public void Dispose() => Rollback();
}
