namespace MudAdmin.Infrastructure.Abstractions.Persistence;

/// <summary>
/// 只读事务状态端口：供需要行锁语义的仓储在写前确认当前已处于事务内。
/// 事务开启/提交仍只由命令管道承载，仓储不得自行开启事务。
/// </summary>
public interface ITransactionState
{
    /// <summary>当前作用域是否已处于活动事务。</summary>
    bool IsActive { get; }
}