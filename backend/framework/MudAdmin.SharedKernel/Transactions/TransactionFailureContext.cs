namespace MudAdmin.SharedKernel.Transactions;

/// <summary>
/// 事务失败根因的流式传递槽：<c>TransactionPipelineBehavior</c> 在回滚前登记刚捕获的异常，
/// FreeSqlUnitOfWork 在内层回滚（rollback-only 标记）时取走并记为 <c>_rootCause</c>（后到不覆盖），
/// 最终由 <see cref="Exceptions.TransactionAbortedException"/> 携带抛出。
/// AsyncLocal 保证同一逻辑流可见、跨逻辑流隔离；接口签名保持不变（docs/adr/0002-cqrs-layering-and-transaction.md）。
/// </summary>
public static class TransactionFailureContext
{
    private static readonly AsyncLocal<Exception?> Failure = new();

    /// <summary>登记当前逻辑流刚发生的失败（管道行为捕获异常、调用回滚前执行）</summary>
    public static void Report(Exception failure) => Failure.Value = failure;

    /// <summary>取走并清除当前逻辑流登记的失败；无登记返回 null</summary>
    public static Exception? Take()
    {
        var failure = Failure.Value;
        Failure.Value = null;
        return failure;
    }
}
