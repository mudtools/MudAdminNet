using MudAdmin.Infrastructure.Abstractions.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>基于 Scoped <see cref="UnitOfWorkManager.Current"/> 的事务状态适配器。</summary>
public sealed class FreeSqlTransactionState(UnitOfWorkManager unitOfWorkManager) : ITransactionState
{
    public bool IsActive => unitOfWorkManager.Current is not null;
}