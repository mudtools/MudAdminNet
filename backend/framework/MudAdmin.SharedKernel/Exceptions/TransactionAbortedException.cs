namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 事务已标记为仅回滚：内层回滚污染根事务后，根终结仍尝试提交被拒绝。
/// <see cref="InnerException"/> 为首次业务根因（后到异常不覆盖）；全局映射 HttpStatus.Error +
/// 统一系统文案（开发环境可含根因），Error 日志携带完整异常链。
/// </summary>
public class TransactionAbortedException : Exception
{
    public TransactionAbortedException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
